using System.Net;
using System.Text;
using BrewAndBite.Web.Models;
using BrewAndBite.Web.Repositories;
using BrewAndBite.Web.Services;
using Microsoft.Extensions.Configuration;
using Stripe;

namespace BrewAndBite.Tests;

public sealed class StripeSessionTests(SqlFixture fixture) : IClassFixture<SqlFixture>
{
    [SqlFact]
    public async Task TestCheckoutUsesSqlTotalAndReusesTheSamePendingSession()
    {
        var buyer=await fixture.Account();
        var cart=new CartRepository(fixture.Store);
        var orders=new OrderRepository(fixture.Store);
        var product=(await new CatalogRepository(fixture.Store).Products()).First(p=>p.InStock);
        var requestId=Guid.NewGuid();
        await cart.Set(buyer.Id,product.Id,2,true);
        var orderId=await orders.Create(buyer,new CheckoutInput(buyer.Name,"03001234567","Takeaway","",null,null,"","Stripe",requestId));
        var detail=await orders.Detail(orderId,buyer.Id);
        Assert.NotNull(detail);

        var configuration=Config("rkcs_test_brewFixture12345","whsec_brewFixture12345");
        using var endpoint=new CheckoutHttpFixture();
        using var http=new HttpClient(endpoint);
        var stripe=new StripeCheckout(configuration,orders,
            new StripeClient("rkcs_test_brewFixture12345",httpClient:new SystemNetHttpClient(http,maxNetworkRetries:0)));

        Assert.True(stripe.Enabled);
        Assert.Equal(CheckoutHttpFixture.Url,await stripe.Pay(buyer.Id,orderId));
        Assert.Equal(CheckoutHttpFixture.Url,await stripe.Pay(buyer.Id,orderId));
        Assert.Equal("cs_test_brew_fixture",await orders.Session(orderId));
        Assert.Equal("Pending",(await orders.Detail(orderId,buyer.Id))!.Order.PaymentStatus);
        Assert.Equal(new[]{"POST /v1/checkout/sessions","GET /v1/checkout/sessions/cs_test_brew_fixture"},endpoint.Paths);
        Assert.Equal($"brew-order-{orderId}-{requestId:N}",endpoint.IdempotencyKey);
        Assert.Contains($"line_items[0][price_data][unit_amount]={decimal.ToInt64(detail.Order.Total*100)}",endpoint.PostedForm);
        Assert.Contains("line_items[0][price_data][currency]=usd",endpoint.PostedForm);

        endpoint.SessionState="complete";
        endpoint.PaymentState="paid";
        endpoint.OrderId=orderId;
        endpoint.RequestId=requestId;
        endpoint.Amount=decimal.ToInt64(detail.Order.Total*100)+1;
        await Assert.ThrowsAsync<CafeException>(()=>stripe.Pay(buyer.Id,orderId));
        Assert.Equal("Pending",(await orders.Detail(orderId,buyer.Id))!.Order.PaymentStatus);
        endpoint.Amount--;
        await stripe.Refresh(detail.Order);
        Assert.Null(await stripe.Pay(buyer.Id,orderId));
        await stripe.Refresh(detail.Order);
        Assert.Equal("Paid",(await orders.Detail(orderId,buyer.Id))!.Order.PaymentStatus);
        Assert.Single(await orders.Notices(buyer.Id),notice=>notice.Message=="Online payment confirmed.");
        using var site=fixture.Site();
        using var client=site.Client(buyer);
        var orderPage=await client.GetStringAsync($"/orders/{orderId}?payment=returned");
        Assert.Contains("Payment successful",orderPage);
        Assert.DoesNotContain("Continue or check payment",orderPage);
    }

    [Theory]
    [InlineData(null,null,"Stripe:SecretKey is missing")]
    [InlineData("pk_test_fixtureKey123456","whsec_brewFixture12345","Stripe:SecretKey must be")]
    [InlineData("rkcs_live_fixtureKey123456","whsec_brewFixture12345","Stripe:SecretKey must be")]
    [InlineData("rkcs_test_tooShort","whsec_brewFixture12345","Stripe:SecretKey must be")]
    [InlineData("sk_live_fixtureKey123456","whsec_brewFixture12345","Stripe:SecretKey must be")]
    [InlineData("sk_test_brewFixture12345",null,"Stripe:WebhookSecret is missing")]
    [InlineData("sk_test_brewFixture12345","whsec_your_placeholder","Stripe:WebhookSecret must be")]
    public void IncompleteOrLiveConfigurationExplainsWhyPaymentIsDisabled(string? key,string? hook,string expected)
    {
        var service=new StripeCheckout(Config(key,hook),new OrderRepository(new SqlStore(Config(key,hook))));
        Assert.False(service.Enabled);
        Assert.Contains(expected,service.ConfigurationProblem);
    }

    [Theory]
    [InlineData("sk_test_brewFixture12345")]
    [InlineData("rk_test_brewFixture12345")]
    [InlineData("rkcs_test_brewFixture12345")]
    public void SupportedTestKeysEnableCheckout(string key)
    {
        var config=Config(key,"whsec_brewFixture12345");
        var service=new StripeCheckout(config,new OrderRepository(new SqlStore(config)));
        Assert.True(service.Enabled);
    }

    private static IConfiguration Config(string? key,string? hook) => new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string,string?>
        {
            ["Stripe:SecretKey"]=key,["Stripe:WebhookSecret"]=hook,["Application:PublicUrl"]="https://localhost:7287"
        }).Build();

    private sealed class CheckoutHttpFixture : HttpMessageHandler
    {
        public const string Url="https://checkout.stripe.test/session-fixture";
        public List<string> Paths {get;}=[];
        public string? IdempotencyKey {get;private set;}
        public string? PostedForm {get;private set;}
        public string SessionState {get;set;}="open";
        public string PaymentState {get;set;}="unpaid";
        public int OrderId {get;set;}
        public Guid RequestId {get;set;}
        public long Amount {get;set;}

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            Paths.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
            if(request.Method==HttpMethod.Post)
            {
                IdempotencyKey=request.Headers.GetValues("Idempotency-Key").Single();
                PostedForm=WebUtility.UrlDecode(await request.Content!.ReadAsStringAsync(cancellationToken));
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content=new StringContent(System.Text.Json.JsonSerializer.Serialize(new
                {
                    id="cs_test_brew_fixture", @object="checkout.session", mode="payment", status=SessionState,
                    url=Url, payment_status=PaymentState, client_reference_id=OrderId.ToString(),
                    currency="usd", amount_total=Amount, livemode=false,
                    metadata=new { brewOrder=OrderId.ToString(), brewRequest=RequestId.ToString("N") }
                }),Encoding.UTF8,"application/json")
            };
        }
    }
}
