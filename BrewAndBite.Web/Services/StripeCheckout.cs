using System.Text.Json;
using System.Globalization;
using BrewAndBite.Web.Models;
using BrewAndBite.Web.Repositories;
using Stripe;
using Stripe.Checkout;

namespace BrewAndBite.Web.Services;

public sealed class StripeCheckout(IConfiguration config,OrderRepository orders,IStripeClient? stripeClient=null)
{
    private string? Key => config["Stripe:SecretKey"]?.Trim();
    private string? WebhookSecret => config["Stripe:WebhookSecret"]?.Trim();
    private string? PublicUrl => config["Application:PublicUrl"]?.Trim();

    public bool Enabled => ConfigurationProblem is null;
    public string? ConfigurationProblem
    {
        get
        {
            if(string.IsNullOrEmpty(Key)) return "Stripe:SecretKey is missing. Set a test-mode secret key.";
            if(!TestCredential(Key)) return "Stripe:SecretKey must be a valid sk_test_, rk_test_, or rkcs_test_ key.";
            if(string.IsNullOrEmpty(WebhookSecret)) return "Stripe:WebhookSecret is missing. Set the webhook signing secret.";
            if(WebhookSecret.StartsWith("whsec_",StringComparison.Ordinal)!=true || !TokenSuffix(WebhookSecret[6..]))
                return "Stripe:WebhookSecret must be a valid whsec_ signing secret.";
            if(!Uri.TryCreate(PublicUrl,UriKind.Absolute,out var origin) ||
                (origin.Scheme!="https" && !(origin.IsLoopback && origin.Scheme=="http")) ||
                origin.AbsolutePath!="/" || !string.IsNullOrEmpty(origin.UserInfo+origin.Query+origin.Fragment))
                return "Application:PublicUrl must be the app origin, such as https://localhost:7287.";
            return null;
        }
    }

    private static bool TestCredential(string key)
    {
        string[] prefixes=["sk_test_","rk_test_","rkcs_test_"];
        return prefixes.Any(prefix=>key.StartsWith(prefix,StringComparison.Ordinal) && TokenSuffix(key[prefix.Length..]));
    }

    private static bool TokenSuffix(string value) =>
        value.Length>=12 && value.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_') &&
        !value.Contains("your_",StringComparison.OrdinalIgnoreCase) &&
        !value.Contains("placeholder",StringComparison.OrdinalIgnoreCase);

    private SessionService Service() => Enabled
        ? new(stripeClient ?? new StripeClient(Key))
        : throw new CafeException("Online payment is currently unavailable.");

    public async Task<string?> Pay(int user,int id)
    {
        var service=Service();
        var detail=await orders.Detail(id,user) ?? throw new CafeException("Order was not found.");
        var order=detail.Order;
        if(order.Method!="Stripe" || order.PaymentStatus!="Pending" || order.Status!="Pending") return null;
        var existing=await orders.Session(id);
        if(existing is not null)
        {
            var session=await service.GetAsync(existing);
            await ApplySession(order,existing,session);
            return session.Status=="open" ? session.Url : null;
        }
        var origin=PublicUrl!.TrimEnd('/');
        var requestId=await orders.RequestId(id);
        var sessionOptions=new SessionCreateOptions
        {
            Mode="payment",
            PaymentMethodTypes=["card"],
            ClientReferenceId=id.ToString(CultureInfo.InvariantCulture),
            CustomerEmail=order.Email,
            SuccessUrl=$"{origin}/orders/{id}?payment=returned",
            CancelUrl=$"{origin}/orders/{id}?payment=cancelled",
            Metadata=new Dictionary<string,string>{{"brewOrder",id.ToString(CultureInfo.InvariantCulture)},{"brewRequest",requestId.ToString("N")}},
            LineItems=[new SessionLineItemOptions
            {
                Quantity=1,
                PriceData=new SessionLineItemPriceDataOptions
                {
                    Currency="usd",
                    UnitAmount=decimal.ToInt64(order.Total*100),
                    ProductData=new SessionLineItemPriceDataProductDataOptions {Name=$"Brew & Bite order {order.Number}"}
                }
            }]
        };
        var created=await service.CreateAsync(sessionOptions,new RequestOptions{IdempotencyKey=$"brew-order-{id}-{requestId:N}"});
        await orders.StoreSession(id,created.Id);
        await ApplySession(order,created.Id,created);
        return created.Status=="open" ? created.Url : null;
    }

    public async Task Refresh(OrderRow order)
    {
        if(!Enabled || order.Method!="Stripe" || order.Status!="Pending" || order.PaymentStatus!="Pending") return;
        if(await orders.Session(order.Id) is { } existing)
            await ApplySession(order,existing,await Service().GetAsync(existing));
    }

    private async Task ApplySession(OrderRow order,string sessionId,Session session)
    {
        var outcome=session switch
        {
            {Status:"complete",PaymentStatus:"paid"} => "Paid",
            {Status:"expired",PaymentStatus:"unpaid"} => "Cancelled",
            _ => null
        };
        if(outcome is null) return;

        var id=order.Id.ToString(CultureInfo.InvariantCulture);
        if(session.Livemode || session.Id!=sessionId || session.Mode!="payment" || session.ClientReferenceId!=id ||
            session.AmountTotal is not long amount || session.Currency!="usd" ||
            session.Metadata is null || !session.Metadata.TryGetValue("brewOrder",out var metadataId) || metadataId!=id ||
            !session.Metadata.TryGetValue("brewRequest",out var request) || !Guid.TryParseExact(request,"N",out var requestId) ||
            amount/100m!=order.Total || requestId!=await orders.RequestId(order.Id))
            throw new CafeException("Stripe returned payment details that do not match this order.");

        await orders.ApplyStripeOutcome(null,order.Id,session.Id,session.PaymentIntentId,amount/100m,requestId,outcome);
    }

    public async Task Cancel(int user,int id)
    {
        var detail=await orders.Detail(id,user) ?? throw new CafeException("Order was not found.");
        if(detail.Order.Method!="Stripe" || detail.Order.PaymentStatus!="Pending" || detail.Order.Status!="Pending")
            throw new CafeException("This checkout can no longer be cancelled.");
        var service=Service();
        var session=await orders.Session(id);
        if(session is null)
        {
            await Pay(user,id);
            session=await orders.Session(id) ?? throw new CafeException("Open checkout again to create a payment session.");
        }
        var current=await service.GetAsync(session);
        if(current.Status=="open") current=await service.ExpireAsync(session);
        await ApplySession(detail.Order,session,current);
        if(current.Status!="expired") throw new CafeException("This checkout can no longer be cancelled. Check the payment status.");
    }

    private static readonly JsonSerializerOptions WebhookJson=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower
    };

    public async Task Accept(string payload,string signature)
    {
        if(string.IsNullOrWhiteSpace(WebhookSecret)) throw new CafeException("Webhook is unavailable.");
        EventUtility.ValidateSignature(payload,signature,WebhookSecret);
        var stripeEvent=JsonSerializer.Deserialize<WebhookEvent>(payload,WebhookJson);
        if(stripeEvent is not { Livemode:false, Id.Length:>0 and <=200 } ||
           stripeEvent.Type is not ("checkout.session.completed" or "checkout.session.expired" or
                "checkout.session.async_payment_succeeded" or "checkout.session.async_payment_failed") ||
           stripeEvent.Data?.Object is not { Object:"checkout.session", Mode:"payment", Id.Length:>0 and <=200 } session ||
           session.Metadata is null || !session.Metadata.TryGetValue("brewOrder",out var idText) ||
           !int.TryParse(idText,out var id) || session.ClientReferenceId!=idText || session.AmountTotal is not long amount ||
           session.Currency!="usd" || !session.Metadata.TryGetValue("brewRequest",out var request) ||
           !Guid.TryParseExact(request,"N",out var requestId)) return;

        var outcome=stripeEvent.Type switch
        {
            "checkout.session.expired"=>"Cancelled",
            "checkout.session.async_payment_failed"=>"Failed",
            _ when session.PaymentStatus=="paid"=>"Paid",
            _=>null
        };
        if(outcome is not null)
            await orders.ApplyStripeOutcome(stripeEvent.Id,id,session.Id,session.PaymentIntent,amount/100m,requestId,outcome);
    }

    private sealed record WebhookEvent(string Id,string Type,bool Livemode,WebhookData? Data);
    private sealed record WebhookData(WebhookSession? Object);
    private sealed record WebhookSession(string Id,string Object,string Mode,string? PaymentStatus,string? Currency,
        long? AmountTotal,string? ClientReferenceId,string? PaymentIntent,Dictionary<string,string>? Metadata);
}
