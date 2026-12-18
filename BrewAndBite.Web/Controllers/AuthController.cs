using System.Security.Claims;
using BrewAndBite.Web.Models;
using BrewAndBite.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BrewAndBite.Web.Controllers;

[Route("auth"), EnableRateLimiting("auth"), RequestSizeLimit(16384)]
public sealed class AuthController(FirebaseSession firebase) : Controller
{
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromForm]string? token,[FromForm]string? fullName,[FromForm]string? phone)
    {
        if(!ValidToken(token)) return BadRequest(new{message="Return to registration and try again."});
        try
        {
            await firebase.Register(token!,fullName,phone);
            return Ok();
        }
        catch(CafeException ex)
        {
            return BadRequest(new{message=ex.Message});
        }
    }

    [HttpPost("session")]
    public async Task<IActionResult> Session([FromForm]string? token,[FromForm]string? returnUrl)
    {
        if(!ValidToken(token)) return BadRequest(new{message="Sign in again to continue."});
        try
        {
            var account=await firebase.Exchange(token!);
            var identity=new ClaimsIdentity([
                new(ClaimTypes.NameIdentifier,account.Id.ToString()),
                new(ClaimTypes.Name,account.Name),
                new(ClaimTypes.Role,account.Role), new("brew:expires",DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds().ToString())
            ],CookieAuthenticationDefaults.AuthenticationScheme);
            await HttpContext.SignInAsync(new ClaimsPrincipal(identity),new AuthenticationProperties{IsPersistent=true});
            return Ok(new{redirect=AccountNavigation.Destination(account.Role,Url.IsLocalUrl(returnUrl)?returnUrl:null)});
        }
        catch(PrivilegedEmailVerificationRequiredException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden,new{code="email_verification_required",message=ex.Message});
        }
        catch(CafeException ex)
        {
            return BadRequest(new{message=ex.Message});
        }
    }

    [Authorize, HttpPost("logout"), DisableRateLimiting]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync();
        return LocalRedirect("/account?loggedOut=1");
    }

    private static bool ValidToken(string? token) => !string.IsNullOrWhiteSpace(token) && token.Length<=12000;
}
