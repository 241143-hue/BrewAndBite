using BrewAndBite.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Stripe;

namespace BrewAndBite.Web.Controllers;

public abstract class CafeController : Controller
{
    protected int Actor => User.UserId();

    protected async Task<IActionResult> Save(string redirect, Func<Task> action, string success)
    {
        try
        {
            if(!ModelState.IsValid) throw new CafeException("Check all form fields and try again.");
            await action();
            TempData["Success"]=success;
        }
        catch(CafeException ex)
        {
            TempData["Error"]=ex.Message;
        }
        catch(StripeException ex)
        {
            HttpContext.RequestServices.GetRequiredService<ILogger<CafeController>>().LogWarning(ex,"Stripe request failed.");
            TempData["Error"]="Stripe could not complete that request. Try again from your order.";
        }
        return LocalRedirect(redirect);
    }
}
