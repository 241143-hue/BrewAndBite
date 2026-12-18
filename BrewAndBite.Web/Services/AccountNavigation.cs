using System.Security.Claims;

namespace BrewAndBite.Web.Services;

public static class AccountNavigation
{
    public static string Destination(ClaimsPrincipal user) =>
        Destination(user.FindFirstValue(ClaimTypes.Role),null);

    public static string Destination(string? role,string? localReturnUrl)
    {
        var path=localReturnUrl?.Split('?', '#')[0];
        var section=path?.Split('/',StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant();
        if(role is "Admin" or "Staff")
            return section=="admin" ? localReturnUrl! : "/admin";
        return path=="/" || section is "dashboard" or "menu" or "cart" or "checkout" or "orders" or "invoices"
            ? localReturnUrl! : "/dashboard";
    }

    public static string Link(string path,string? returnUrl) =>
        string.IsNullOrEmpty(returnUrl) ? path : $"{path}?returnUrl={Uri.EscapeDataString(returnUrl)}";
}
