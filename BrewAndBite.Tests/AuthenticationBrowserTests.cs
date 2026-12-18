using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BrewAndBite.Web.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace BrewAndBite.Tests;

public sealed class AuthenticationBrowserTests(SqlFixture fixture) : IClassFixture<SqlFixture>
{
    [AuthEmulatorFact]
    public async Task CustomersSignInWithoutVerificationButAdminRequiresIt()
    {
        using var site=new TestSite(fixture.Connection,FirebaseEmulator:true);
        using var certificate=TestSite.Certificate();
        site.UseKestrel(options=>options.Listen(IPAddress.Loopback,0,listener=>listener.UseHttps(certificate)));
        using var started=site.CreateClient();
        var origin=site.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var emulatorOrigin="http://"+Environment.GetEnvironmentVariable("FIREBASE_AUTH_EMULATOR_HOST");
        using var emulator=new HttpClient {BaseAddress=new Uri(emulatorOrigin)};
        using var driver=await Playwright.CreateAsync();
        var channel=Environment.GetEnvironmentVariable("BREW_TEST_BROWSER");
        await using var browser=await driver.Chromium.LaunchAsync(new() {Channel=channel=="chromium"?null:channel,Headless=true});
        await using var context=await browser.NewContextAsync(new(){IgnoreHTTPSErrors=true});
        var page=await context.NewPageAsync();
        page.SetDefaultTimeout(20000);
        page.PageError+=(_,error)=>Console.WriteLine($"Browser script error: {error}");
        page.RequestFailed+=(_,request)=>Console.WriteLine($"Browser request failed: {new Uri(request.Url).AbsolutePath}: {request.Failure}");
        var email=$"brew-{Guid.NewGuid():N}@example.test";
        const string password="BrewCup!427";
        const string newPassword="BrewCup!729";
        const string name="Test Registration";
        const string phone="+92 300 1234567";
        var accounts=new AccountRepository(fixture.Store);

        await page.GotoAsync(origin+"/account");
        await page.GetByRole(AriaRole.Link,new(){Name="Create Account",Exact=true}).ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(origin+"/register");
        await page.GetByLabel("Full name").FillAsync(name);
        await page.GetByLabel("Email address").FillAsync(email);
        await page.GetByLabel("Phone number").FillAsync(phone);
        await page.GetByLabel("Password",new(){Exact=true}).FillAsync(password);
        await page.GetByLabel("Confirm password",new(){Exact=true}).FillAsync("different password");
        await page.GetByRole(AriaRole.Button,new(){Name="Show password",Exact=true}).ClickAsync();
        await Assertions.Expect(page.Locator("#register-password")).ToHaveAttributeAsync("type","text");
        await Assertions.Expect(page.Locator("#register-password")).ToHaveValueAsync(password);
        await page.GetByRole(AriaRole.Button,new(){Name="Hide password",Exact=true}).ClickAsync();
        await Assertions.Expect(page.Locator("#register-password")).ToHaveAttributeAsync("type","password");
        await page.GetByRole(AriaRole.Button,new(){Name="Show confirm password",Exact=true}).ClickAsync();
        await Assertions.Expect(page.Locator("#register-confirm-password")).ToHaveAttributeAsync("type","text");
        await page.GetByRole(AriaRole.Button,new(){Name="Hide confirm password",Exact=true}).ClickAsync();
        var register=page.GetByRole(AriaRole.Button,new(){Name="Create Account",Exact=true});
        await register.ClickAsync();
        await Assertions.Expect(page.GetByLabel("Confirm password",new(){Exact=true})).ToHaveJSPropertyAsync("validationMessage","The passwords do not match.");
        await Assertions.Expect(page.Locator("[data-field-error]")).ToHaveTextAsync("The passwords do not match.");
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Correct the highlighted fields");
        Assert.Empty(await accounts.Customers(email,""));
        await page.GetByLabel("Confirm password",new(){Exact=true}).FillAsync(password);
        await page.GetByLabel("Phone number").FillAsync("0313245363333");
        await Assertions.Expect(page.Locator("#register-phone-error")).ToHaveTextAsync(
            "Enter exactly 11 digits for a Pakistani mobile number starting with 03.");
        await register.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Correct the highlighted fields");
        await Assertions.Expect(page).ToHaveURLAsync(origin+"/register");
        await page.GetByLabel("Phone number").FillAsync("03132453633");
        await Assertions.Expect(page.Locator("#register-phone-error")).ToHaveCountAsync(0);
        foreach(var invalid in new[]{"", "123", "1234567890123456", "0300abc4567"})
        {
            await page.GetByLabel("Phone number").FillAsync(invalid);
            await register.ClickAsync();
            var phoneError=page.Locator("#register-phone-error");
            await Assertions.Expect(phoneError).ToBeVisibleAsync();
            if(invalid.Length>0)
                await Assertions.Expect(phoneError).ToContainTextAsync(invalid.Contains("abc")?"Use digits":"7 to 15 digits");
            await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Correct the highlighted fields");
            await Assertions.Expect(page).ToHaveURLAsync(origin+"/register");
        }
        Assert.Empty(await accounts.Customers(email,""));
        await page.GetByLabel("Phone number").FillAsync(phone);
        await Assertions.Expect(page.Locator("#register-phone-error")).ToHaveCountAsync(0);
        await register.ClickAsync();
        await Assertions.Expect(page.GetByText("Your account is ready.",new(){Exact=false})).ToBeVisibleAsync(new(){Timeout=25000});
        var customer=Assert.Single(await accounts.Customers(email,""));
        Assert.Equal("Customer",customer.Role);
        Assert.Equal(name,customer.Name);
        Assert.Equal(phone,customer.Phone);

        using var identity=await ProviderCall("accounts:signInWithPassword",new{email,password,returnSecureToken=true});
        Assert.Equal(customer.Uid,identity.RootElement.GetProperty("localId").GetString());
        var token=identity.RootElement.GetProperty("idToken").GetString()!;
        var direct=await page.EvaluateAsync<JsonElement>("""
            async token => {
                const field=document.querySelector('input[name=__RequestVerificationToken]');
                const retry=await fetch('/auth/register',{method:'POST',body:new URLSearchParams({
                    token,__RequestVerificationToken:field.value,fullName:'Changed name',phone:'5551234567',role:'Admin'
                })});
                return retry.status;
            }
            """,token);
        Assert.Equal(200,direct.GetInt32());
        Assert.Equal(customer,Assert.Single(await accounts.Customers(email,"")));
        Assert.DoesNotContain(await context.CookiesAsync(),cookie=>cookie.Name=="__Host-brew-session");
        await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Resend verification email"})).ToBeHiddenAsync();
        using(var codes=JsonDocument.Parse(await emulator.GetStringAsync($"/emulator/v1/projects/{TestSite.DemoProject}/oobCodes")))
        {
            if(codes.RootElement.TryGetProperty("oobCodes",out var pending))
                Assert.DoesNotContain(pending.EnumerateArray(),code=>code.GetProperty("email").GetString()==email);
        }

        await page.GetByLabel("Password",new(){Exact=true}).FillAsync("wrong-password");
        await page.GetByRole(AriaRole.Button,new(){Name="Show password",Exact=true}).ClickAsync();
        await Assertions.Expect(page.Locator("#signin-password")).ToHaveAttributeAsync("type","text");
        await page.GetByRole(AriaRole.Button,new(){Name="Hide password",Exact=true}).ClickAsync();
        await Login("wrong-password");
        await Assertions.Expect(page.Locator("[data-field-error]").Filter(new(){HasText="Check your email address and password."})).ToBeVisibleAsync();
        await Login(password);
        await Assertions.Expect(page).ToHaveURLAsync(origin+"/dashboard");
        var customerNav=page.GetByRole(AriaRole.Navigation,new(){Name="Main navigation"});
        foreach(var label in new[]{"Home","Our Menu","Our Story","My Account","My Profile"})
            await Assertions.Expect(customerNav.GetByRole(AriaRole.Link,new(){Name=label,Exact=true})).ToBeVisibleAsync();
        var profile=page.Locator("#profile");
        await Assertions.Expect(profile.GetByLabel("Name")).ToHaveValueAsync(name);
        await Assertions.Expect(profile.GetByLabel("Phone")).ToHaveValueAsync(phone);
        var cookie=Assert.Single(await context.CookiesAsync(),c=>c.Name=="__Host-brew-session");
        Assert.True(cookie.HttpOnly && cookie.Secure);
        await page.GotoAsync(origin+"/admin");
        Assert.Equal("/forbidden",new Uri(page.Url).AbsolutePath);
        await page.GotoAsync(origin+"/dashboard");
        await SignOut();
        await page.GotoAsync(origin+"/dashboard");
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/account\\?ReturnUrl=",System.Text.RegularExpressions.RegexOptions.IgnoreCase));

        await fixture.Provision(customer.Uid,"Admin");
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>fixture.Provision(customer.Uid,null));
        await page.GotoAsync(origin+"/account?returnUrl=%2Fcart");
        var blocked=await page.RunAndWaitForResponseAsync(()=>Login(password),
            response=>new Uri(response.Url).AbsolutePath=="/auth/session");
        Assert.Equal(403,blocked.Status);
        await Assertions.Expect(page.Locator("[data-auth-message]")).ToContainTextAsync("Verify your email before signing in as Admin or Staff.");
        Assert.DoesNotContain(await context.CookiesAsync(),item=>item.Name=="__Host-brew-session");
        await page.GetByRole(AriaRole.Button,new(){Name="Resend verification email"}).ClickAsync();
        await Assertions.Expect(page.GetByText("Verification email sent.",new(){Exact=false})).ToBeVisibleAsync();
        var verifiedCode=await EmailCode("VERIFY_EMAIL");
        using var verified=await ProviderCall("accounts:update",new{oobCode=verifiedCode});
        Assert.Equal(email,verified.RootElement.GetProperty("email").GetString());
        await Login(password);
        await Assertions.Expect(page).ToHaveURLAsync(origin+"/admin");
        var adminNav=page.GetByRole(AriaRole.Navigation,new(){Name="Storefront navigation"});
        await Assertions.Expect(adminNav.GetByRole(AriaRole.Link,new(){Name="My Profile",Exact=true})).ToHaveAttributeAsync("href","/admin/profile");
        var artifact=Environment.GetEnvironmentVariable("BREW_BROWSER_ARTIFACTS");
        if(!string.IsNullOrWhiteSpace(artifact))
        {
            Directory.CreateDirectory(artifact);
            await page.ScreenshotAsync(new(){Path=Path.Combine(artifact,"admin-preview.png"),FullPage=true});
        }
        await page.GotoAsync(origin+"/admin/products?edit=0");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading,new(){Name="Products",Exact=true})).ToBeVisibleAsync();
        await page.GetByLabel("Product name").FillAsync("Validation test product");
        await page.GetByLabel("Price (USD)").FillAsync("2.50");
        await page.GetByLabel("Stock",new(){Exact=true}).FillAsync("1");
        await page.GetByLabel("Description").FillAsync("Sample product description.");
        await page.Locator("[data-product-image]").SetInputFilesAsync(new FilePayload
        {
            Name="product.gif", MimeType="image/gif", Buffer=[1,2,3]
        });
        await Assertions.Expect(page.Locator("[data-field-error]")).ToHaveTextAsync("Upload a JPEG or PNG image.");
        await page.GetByRole(AriaRole.Button,new(){Name="Save product"}).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Correct the highlighted fields");
        await page.GotoAsync(origin+"/admin/coupons?edit=0");
        await page.GetByLabel("Discount",new(){Exact=true}).FillAsync("101");
        await page.GetByRole(AriaRole.Button,new(){Name="Save coupon"}).ClickAsync();
        var discountError=page.Locator("[data-field-error]").Filter(new(){HasText="Enter a percentage discount of 100 or less."});
        await Assertions.Expect(discountError).ToBeVisibleAsync();
        await page.GetByLabel("Discount type").SelectOptionAsync("Fixed");
        await Assertions.Expect(discountError).ToHaveCountAsync(0);
        await page.GotoAsync(origin+"/admin/reports");
        await page.GetByLabel("From (UTC)").FillAsync("2026-12-15");
        await page.GetByLabel("Through (UTC)").FillAsync("2026-12-14");
        await page.GetByRole(AriaRole.Button,new(){Name="Run report"}).ClickAsync();
        await Assertions.Expect(page.Locator("[data-field-error]")).ToHaveTextAsync("Choose an end date on or after the start date.");
        await page.GotoAsync(origin+"/admin/settings");
        await page.GetByLabel("Phone",new(){Exact=true}).FillAsync("123");
        await page.GetByRole(AriaRole.Button,new(){Name="Save settings"}).ClickAsync();
        await Assertions.Expect(page.Locator("[data-field-error]")).ToHaveTextAsync("Enter a phone number with 7 to 15 digits.");
        await page.GetByLabel("Phone",new(){Exact=true}).FillAsync("");
        await page.GetByRole(AriaRole.Button,new(){Name="Save settings"}).ClickAsync();
        await Assertions.Expect(page.GetByText("Settings saved.",new(){Exact=true})).ToBeVisibleAsync();
        await page.GotoAsync(origin+"/admin/profile");
        await SignOut();

        await page.GetByRole(AriaRole.Link,new(){Name="Forgot Password?"}).ClickAsync();
        await page.GetByLabel("Email address").FillAsync(email);
        await page.GetByRole(AriaRole.Button,new(){Name="Send reset link"}).ClickAsync();
        await Assertions.Expect(page.GetByText("a reset link will arrive shortly.",new(){Exact=false})).ToBeVisibleAsync();
        var resetCode=await EmailCode("PASSWORD_RESET");
        using var reset=await ProviderCall("accounts:resetPassword",new{oobCode=resetCode,newPassword});

        await fixture.Provision(customer.Uid,"Staff");
        await page.GotoAsync(origin+"/account");
        await Login(newPassword);
        await Assertions.Expect(page).ToHaveURLAsync(origin+"/admin");
        await page.GotoAsync(origin+"/admin/orders");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading,new(){Name="Orders",Exact=true})).ToBeVisibleAsync();
        await page.GotoAsync(origin+"/admin/products");
        Assert.Equal("/forbidden",new Uri(page.Url).AbsolutePath);

        async Task Login(string value)
        {
            await page.GetByLabel("Email address").FillAsync(email);
            await page.GetByLabel("Password",new(){Exact=true}).FillAsync(value);
            await page.GetByRole(AriaRole.Button,new(){Name="Sign in",Exact=true}).ClickAsync();
        }
        async Task SignOut()
        {
            await page.GetByRole(AriaRole.Button,new(){Name="Sign out",Exact=true}).ClickAsync();
            await Assertions.Expect(page.GetByText("You have signed out.",new(){Exact=true})).ToBeVisibleAsync();
            Assert.DoesNotContain(await context.CookiesAsync(),item=>item.Name=="__Host-brew-session");
        }
        async Task<JsonDocument> ProviderCall(string action,object body)
        {
            using var response=await emulator.PostAsJsonAsync($"/identitytoolkit.googleapis.com/v1/{action}?key=fake-api-key",body);
            response.EnsureSuccessStatusCode();
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        }
        async Task<string> EmailCode(string type)
        {
            using var codes=JsonDocument.Parse(await emulator.GetStringAsync($"/emulator/v1/projects/{TestSite.DemoProject}/oobCodes"));
            return codes.RootElement.GetProperty("oobCodes").EnumerateArray()
                .Last(code=>code.GetProperty("email").GetString()==email && code.GetProperty("requestType").GetString()==type)
                .GetProperty("oobCode").GetString()!;
        }
    }
}
