using BrewAndBite.Web.Models;
using BrewAndBite.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Stripe;

namespace BrewAndBite.Web.Controllers;

[Route("webhooks/stripe")]
public sealed class StripeWebhookController(StripeCheckout stripe) : ControllerBase
{
    [HttpPost, IgnoreAntiforgeryToken, RequestSizeLimit(1024*1024)]
    public async Task<IActionResult> Webhook()
    {
        using var reader=new StreamReader(Request.Body);
        try
        {
            await stripe.Accept(await reader.ReadToEndAsync(HttpContext.RequestAborted),Request.Headers["Stripe-Signature"].ToString());
            return Ok();
        }
        catch(Exception ex) when(ex is StripeException or CafeException or System.Text.Json.JsonException or FormatException or OverflowException)
        {
            return BadRequest();
        }
    }
}
