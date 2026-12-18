using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using BrewAndBite.Web.Components;
using BrewAndBite.Web.Models;
using BrewAndBite.Web.Repositories;
using BrewAndBite.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

const string setupSwitch="--check-setup";
var checkSetup=args.Contains(setupSwitch,StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(arg=>arg!=setupSwitch).ToArray());
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("en-US");
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddControllersWithViews(options => { options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes=true; options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()); });
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddSingleton<SqlStore>();
builder.Services.AddScoped<AccountRepository>();
builder.Services.AddScoped<CatalogRepository>();
builder.Services.AddScoped<AdminRepository>();
builder.Services.AddScoped<CartRepository>();
builder.Services.AddScoped<OrderRepository>();
builder.Services.AddSingleton<FirebaseAuthSettings>();
builder.Services.AddScoped<FirebaseSession>();
builder.Services.AddScoped<StripeCheckout>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name="__Host-brew-session";
    options.Cookie.Path="/";
    options.Cookie.HttpOnly=true;
    options.Cookie.SecurePolicy=CookieSecurePolicy.Always;
    options.Cookie.SameSite=SameSiteMode.Lax;
    options.LoginPath="/account";
    options.AccessDeniedPath="/forbidden";
    options.ExpireTimeSpan=TimeSpan.FromHours(8);
    options.SlidingExpiration=false;
    options.Events.OnValidatePrincipal=async context =>
    {
        var principal=context.Principal;
        if(principal?.Identity?.IsAuthenticated!=true) return;
        var account=await context.HttpContext.RequestServices.GetRequiredService<AccountRepository>().Find(principal.UserId());
        if(account is null || !account.Enabled || !principal.IsInRole(account.Role))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync();
        }
    };
});
builder.Services.AddAuthorizationBuilder().AddPolicy("StaffAccess", p=>p.RequireRole("Admin","Staff"));
builder.Services.AddAntiforgery(options=>options.Cookie.SecurePolicy=CookieSecurePolicy.Always);
builder.Services.AddRateLimiter(options=>
{
    options.RejectionStatusCode=StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context=>RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _=>new FixedWindowRateLimiterOptions{PermitLimit=20,Window=TimeSpan.FromMinutes(1)}));
});
var app = builder.Build();
if(checkSetup)
{
    await using var diagnosticApp=app;
    await LocalSetupReport.WriteAsync(app.Services,app.Configuration,app.Environment,Console.Out);
    return;
}
app.UseExceptionHandler("/Error", createScopeForErrors: true);
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();
app.UseStatusCodePagesWithReExecute("/status/{0}");
app.Use(async(context,next)=>
{
    context.Response.Headers.XContentTypeOptions="nosniff";
    context.Response.Headers.XFrameOptions="DENY";
    context.Response.Headers["Referrer-Policy"]="strict-origin-when-cross-origin";
    await next();
});
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapControllers();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

public partial class Program;
