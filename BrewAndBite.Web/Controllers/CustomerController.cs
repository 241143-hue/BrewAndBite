using BrewAndBite.Web.Models;
using BrewAndBite.Web.Repositories;
using BrewAndBite.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Stripe;

namespace BrewAndBite.Web.Controllers;

[Authorize,Route("actions")]
public sealed class CustomerController(CartRepository carts,AccountRepository accounts,OrderRepository orders,StripeCheckout stripe,
    ILogger<CustomerController> logger) : CafeController
{
    [HttpPost("cart/{product:int}")]
    public Task<IActionResult> Cart(int product,[FromForm,BindRequired]int quantity,[FromForm]bool add,[FromForm]string? returnUrl)
    {
        var destination=returnUrl is "/menu" or "/checkout" ||
            (returnUrl?.StartsWith("/menu?",StringComparison.Ordinal)==true && Url.IsLocalUrl(returnUrl))
            ? returnUrl! : "/cart";
        return Save(destination,()=>carts.Set(Actor,product,quantity,add),"Cart updated.");
    }

    [HttpPost("coupon")]
    public Task<IActionResult> Coupon([FromForm]string? code) =>
        Save("/cart",()=>carts.Apply(Actor,code),string.IsNullOrWhiteSpace(code)?"Coupon removed.":"Coupon applied.");

    [HttpPost("profile")]
    public Task<IActionResult> Profile([FromForm]string name,[FromForm]string? phone,[FromForm]bool admin) =>
        Save(admin && (User.IsInRole("Admin") || User.IsInRole("Staff"))?"/admin/profile":"/dashboard",
            ()=>accounts.Profile(Actor,name,phone ?? ""),"Profile saved.");

    [HttpPost("notices")]
    public Task<IActionResult> Notices() => Save("/dashboard",()=>orders.MarkRead(Actor),"Notifications marked as read.");

    [HttpPost("review/{id:int}/{product:int}")]
    public Task<IActionResult> Review(int id,int product,[FromForm]int stars,[FromForm]string? comment) =>
        Save($"/orders/{id}",()=>orders.Review(Actor,id,product,stars,comment ?? ""),"Review saved.");

    [HttpPost("checkout"), RequestSizeLimit(8192)]
    public async Task<IActionResult> Checkout([FromForm]CheckoutForm input)
    {
        int? id=null;
        try
        {
            var invalidCoordinates=ModelState.Any(field=>field.Value?.Errors.Count>0 &&
                (field.Key.EndsWith("latitude",StringComparison.OrdinalIgnoreCase) || field.Key.EndsWith("longitude",StringComparison.OrdinalIgnoreCase)));
            var errors=input.Errors(stripe.Enabled,invalidCoordinates);
            if(input.RequestId==Guid.Empty) input.RequestId=Guid.NewGuid();
            if(errors.Count>0)
            {
                TempData[CheckoutFeedback.TempDataKey]=System.Text.Json.JsonSerializer.Serialize(new CheckoutFeedback(input,errors));
                TempData["Error"]="Correct the highlighted checkout fields and try again.";
                return LocalRedirect("/checkout");
            }
            var user=await accounts.Find(Actor) ?? throw new CafeException("Sign in to continue.");
            id=await orders.Create(user,input.ToInput());
            if(input.Payment=="Stripe" && await stripe.Pay(Actor,id.Value) is { } checkoutUrl) return Redirect(checkoutUrl);
            TempData["Success"]="Order placed.";
        }
        catch(CafeException ex)
        {
            TempData["Error"]=ex.Message;
            if(id is null) TempData[CheckoutFeedback.TempDataKey]=System.Text.Json.JsonSerializer.Serialize(new CheckoutFeedback(input,new()));
        }
        catch(StripeException ex)
        {
            logger.LogWarning(ex,"Stripe Checkout failed for order {OrderId}",id);
            TempData["Error"]="Checkout is temporarily unavailable. Resume payment from your order.";
        }
        return LocalRedirect(id is null?"/checkout":$"/orders/{id}");
    }

    [HttpPost("stripe/{id:int}")]
    public async Task<IActionResult> Pay(int id)
    {
        try
        {
            if(await stripe.Pay(Actor,id) is { } url) return Redirect(url);
            return LocalRedirect($"/orders/{id}?payment=checked");
        }
        catch(CafeException ex)
        {
            TempData["Error"]=ex.Message;
        }
        catch(StripeException ex)
        {
            logger.LogWarning(ex,"Stripe Checkout could not be resumed for order {OrderId}",id);
            TempData["Error"]="Online checkout could not be opened. Try again shortly.";
        }
        return LocalRedirect($"/orders/{id}");
    }

    [HttpPost("stripe/{id:int}/cancel")]
    public Task<IActionResult> Cancel(int id) => Save($"/orders/{id}",()=>stripe.Cancel(Actor,id),"Stripe checkout cancelled.");

}
