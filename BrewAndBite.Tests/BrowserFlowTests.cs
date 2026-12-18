using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using System.Net;
using BrewAndBite.Web.Repositories;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Playwright;

namespace BrewAndBite.Tests;

public sealed class BrowserFlowTests(SqlFixture fixture) : IClassFixture<SqlFixture>
{
    [BrowserFact]
    public async Task BrowserPlacesCashOrderAndStaffStatusReachesCustomerOverSignalR()
    {
        var customer=await fixture.Account();
        var staff=await fixture.Account("Staff");
        var admin=await fixture.Account("Admin");
        var products=(await new CatalogRepository(fixture.Store).Products()).Where(p=>p.InStock && p.Stock>=3).Take(2).ToArray();
        var product=products[0];
        var secondProduct=products[1];
        using var site=fixture.Site();
        using var certificate=TestSite.Certificate();
        site.UseKestrel(options=>options.Listen(IPAddress.Loopback,0,listener=>listener.UseHttps(certificate)));
        using var host=site.CreateClient(new WebApplicationFactoryClientOptions{HandleCookies=false});
        using var driver=await Playwright.CreateAsync();
        var channel=Environment.GetEnvironmentVariable("BREW_TEST_BROWSER");
        await using var browser=await driver.Chromium.LaunchAsync(new() { Channel=channel=="chromium"?null:channel,Headless=true,Args=["--no-proxy-server"] });
        var origin=site.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var transport=new HttpClient(new HttpClientHandler{
            UseProxy=false,ServerCertificateCustomValidationCallback=HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
        });
        using var response=await transport.GetAsync(origin+"/");
        response.EnsureSuccessStatusCode();
        await using var customerBrowser=await browser.NewContextAsync(new(){IgnoreHTTPSErrors=true,ViewportSize=new(){Width=390,Height=844}, Geolocation=new(){Latitude=51.5f,Longitude=-0.12f}, Permissions=["geolocation"]});

        await customerBrowser.RouteAsync("https://fonts.googleapis.com/**",route=>route.FulfillAsync(new(){ContentType="text/css",Body=""}));
        await customerBrowser.RouteAsync("https://tile.openstreetmap.org/**",route=>route.FulfillAsync(new()
        {
            ContentType="image/png",
            BodyBytes=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aeyoAAAAASUVORK5CYII=")
        }));
        var page=await customerBrowser.NewPageAsync();
        page.SetDefaultTimeout(15000);
        await SetSession(page,origin,site.Cookie(customer));
        await page.GotoAsync(origin+"/");


        var artifact=Environment.GetEnvironmentVariable("BREW_BROWSER_ARTIFACTS");
        if(!string.IsNullOrWhiteSpace(artifact))
        {
            Directory.CreateDirectory(artifact);
            await page.ScreenshotAsync(new(){Path=Path.Combine(artifact,"home-mobile.png"),FullPage=true});
            await page.SetViewportSizeAsync(1440,960);
            await page.ScreenshotAsync(new(){Path=Path.Combine(artifact,"home-desktop.png"),FullPage=false});
            await page.SetViewportSizeAsync(390,844);
        }
        Assert.Contains("Good coffee.",await page.Locator("h1").InnerTextAsync());
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"));
        await page.GetByRole(AriaRole.Link,new(){Name="Explore the menu",Exact=true}).First.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading,new(){Name="On the menu"})).ToBeVisibleAsync();
        var menuPhotos=page.Locator(".product-photo img");
        await Assertions.Expect(menuPhotos).ToHaveCountAsync(25);
        foreach(var photo in await menuPhotos.AllAsync())
        {
            await photo.ScrollIntoViewIfNeededAsync();
            await Assertions.Expect(photo).ToHaveJSPropertyAsync("complete",true);
            Assert.True(await photo.EvaluateAsync<bool>("img => img.naturalWidth > 0 && getComputedStyle(img).objectFit === 'contain'"));
        }
        var coldCoffee=page.GetByRole(AriaRole.Navigation,new(){Name="Menu categories"}).GetByRole(AriaRole.Link,new(){Name="Cold Coffee",Exact=true});
        await coldCoffee.ClickAsync();
        await Assertions.Expect(menuPhotos).ToHaveCountAsync(4);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading,new(){Name="Cold Brew",Exact=true})).ToBeVisibleAsync();
        await page.GotoAsync($"{origin}/menu/{product.Id}");
        await Assertions.Expect(page.Locator(".detail-photo")).ToHaveCSSAsync("object-fit","contain");
        await page.GetByRole(AriaRole.Button,new(){Name="Add to cart"}).ClickAsync();
        await Assertions.Expect(page.GetByText("Cart updated.",new(){Exact=true})).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link,new(){Name="Continue browsing",Exact=false}).ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(origin+"/menu");
        var menuUrl=page.Url;
        var firstCard=page.Locator($".product-card:has([data-cart-region='product-{product.Id}'])");
        var secondCard=page.Locator($".product-card:has([data-cart-region='product-{secondProduct.Id}'])");
        await Quantity(firstCard,product.Name,1);
        await page.EvaluateAsync("() => window.brewCartTest = true");
        await firstCard.GetByRole(AriaRole.Button,new(){Name=$"Increase quantity for {product.Name}",Exact=true}).ClickAsync();
        await Quantity(firstCard,product.Name,2);
        await secondCard.GetByRole(AriaRole.Button,new(){Name=$"Add to cart — {secondProduct.Name}",Exact=true}).ClickAsync();
        await Quantity(secondCard,secondProduct.Name,1);
        await secondCard.GetByRole(AriaRole.Button,new(){Name=$"Decrease quantity for {secondProduct.Name}",Exact=true}).ClickAsync();
        await Assertions.Expect(secondCard.GetByRole(AriaRole.Button,new(){Name=$"Add to cart — {secondProduct.Name}",Exact=true})).ToBeVisibleAsync();
        await secondCard.GetByRole(AriaRole.Button,new(){Name=$"Add to cart — {secondProduct.Name}",Exact=true}).ClickAsync();
        await Assertions.Expect(page.Locator(".menu-cart-bar")).ToContainTextAsync("3 in cart");
        await Assertions.Expect(page.Locator(".menu-cart-bar")).ToContainTextAsync(BrewAndBite.Web.Models.CafeRules.Money(2*product.Price+secondProduct.Price));
        Assert.True(await page.EvaluateAsync<bool>("() => window.brewCartTest === true"));
        await Assertions.Expect(page).ToHaveURLAsync(menuUrl);
        await page.GetByRole(AriaRole.Link,new(){Name="View cart",Exact=true}).ClickAsync();
        await page.GetByRole(AriaRole.Button,new(){Name=$"Decrease quantity for {product.Name}",Exact=true}).ClickAsync();
        await Quantity(page.Locator(".cart-line").Filter(new(){HasText=product.Name}),product.Name,1);
        await page.GetByRole(AriaRole.Link,new(){Name="Checkout",Exact=true}).ClickAsync();
        var checkoutSummary=page.Locator(".checkout-summary");
        await Quantity(checkoutSummary,product.Name,1);
        await Quantity(checkoutSummary,secondProduct.Name,1);
        await Assertions.Expect(page.GetByRole(AriaRole.Radio,new(){Name="Pay online with Stripe",Exact=false})).ToBeDisabledAsync();
        await page.GetByLabel("How would you like your order?").SelectOptionAsync("Delivery");
        await page.GetByLabel("Delivery address").FillAsync("Temporary delivery address");
        await checkoutSummary.GetByRole(AriaRole.Button,new(){Name=$"Increase quantity for {product.Name}",Exact=true}).ClickAsync();
        await Quantity(checkoutSummary,product.Name,2);
        await Assertions.Expect(page.GetByLabel("Delivery address")).ToHaveValueAsync("Temporary delivery address");
        await page.GetByLabel("Delivery address").FillAsync("");
        await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Use my current location"})).ToBeVisibleAsync();
        await page.GetByLabel("Full name").FillAsync("");
        await page.GetByLabel("Contact number").FillAsync("123");
        await page.GetByRole(AriaRole.Button,new(){Name="Place order"}).ClickAsync();
        await Assertions.Expect(page.Locator("#checkout-name-error")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#checkout-phone-error")).ToHaveTextAsync("Enter a phone number with 7 to 15 digits.");
        await Assertions.Expect(page.Locator("#checkout-address-error")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Correct the highlighted fields");
        await page.GetByLabel("Full name").FillAsync("Local Customer");
        await page.GetByLabel("Delivery address").FillAsync("42 Test Lane");
        var publicMap=page.GetByRole(AriaRole.Link,new(){Name="Open in Google Maps"});
        Assert.Contains("42 Test Lane",Uri.UnescapeDataString((await publicMap.GetAttributeAsync("href"))!));
        var rejected=await page.RunAndWaitForResponseAsync(async()=>await page.EvaluateAsync(
            "() => HTMLFormElement.prototype.submit.call(document.querySelector('#checkout-form'))"),
            response=>response.Request.Method=="GET" && new Uri(response.Url).AbsolutePath=="/checkout");
        Assert.Contains("Correct the highlighted checkout fields",await rejected.TextAsync());
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Correct the highlighted checkout fields");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        await Assertions.Expect(page.Locator("#checkout-phone-error")).ToHaveTextAsync("Enter a phone number with 7 to 15 digits.");
        await Assertions.Expect(page.GetByLabel("Delivery address")).ToHaveValueAsync("42 Test Lane");
        await page.GetByLabel("Contact number").FillAsync("+1 202-555-0100");
        await Assertions.Expect(page.Locator("#checkout-phone-error")).ToHaveCountAsync(0);
        if(!string.IsNullOrWhiteSpace(artifact))
            await page.ScreenshotAsync(new(){Path=Path.Combine(artifact,"checkout-mobile.png"),FullPage=true});
        await page.GetByRole(AriaRole.Button,new(){Name="Choose a pin on the map"}).ClickAsync();
        await Assertions.Expect(page.Locator("[data-pin-preview]")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button,new(){Name="Use center of map as pin"}).ClickAsync();
        await Assertions.Expect(page.Locator(".delivery-pin-marker")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("[data-coordinates]")).ToContainTextAsync("Latitude");
        await page.GetByRole(AriaRole.Button,new(){Name="Use my current location"}).ClickAsync();
        await Assertions.Expect(page.GetByText("Coordinates saved.",new(){Exact=false})).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("[data-coordinates]")).ToContainTextAsync("51.500000");
        await page.GetByRole(AriaRole.Button,new(){Name="Place order"}).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading,new(){Name="Order tracking"})).ToBeVisibleAsync();
        var orderUrl=page.Url;
        var orderId=int.Parse(new Uri(orderUrl).Segments.Last());
        await Assertions.Expect(page.GetByText("Order placed.",new(){Exact=true})).ToBeVisibleAsync();

        await using var staffBrowser=await browser.NewContextAsync(new(){IgnoreHTTPSErrors=true});
        await staffBrowser.RouteAsync("https://fonts.googleapis.com/**",route=>route.FulfillAsync(new(){ContentType="text/css",Body=""}));

        var staffPage=await staffBrowser.NewPageAsync();
        staffPage.SetDefaultTimeout(15000);
        await SetSession(staffPage,origin,site.Cookie(staff));
        await staffPage.GotoAsync($"{origin}/admin/orders/{orderId}");
        await Assertions.Expect(staffPage.GetByText("42 Test Lane",new(){Exact=false})).ToBeVisibleAsync();
        var mapLink=await staffPage.GetByRole(AriaRole.Link,new(){Name="Open in Google Maps"}).GetAttributeAsync("href");
        Assert.Contains("51.500000,-0.120000",Uri.UnescapeDataString(mapLink!));
        await Assertions.Expect(staffPage.Locator("select[name='status'] option[value='Ready']")).ToHaveJSPropertyAsync("disabled",true);
        await staffPage.GetByLabel("Update status").SelectOptionAsync("Accepted");
        await staffPage.GetByRole(AriaRole.Button,new(){Name="Update order"}).ClickAsync();
        await Assertions.Expect(staffPage.Locator(".tracking-badges").GetByText("Accepted",new(){Exact=true})).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".tracking-badges").GetByText("Accepted",new(){Exact=true})).ToBeVisibleAsync(new(){Timeout=23000});
        Assert.Equal(orderUrl,page.Url);

        await SetSession(staffPage,origin,site.Cookie(admin));
        await staffPage.GotoAsync(origin+"/admin/orders");
        var filterStatuses=await staffPage.Locator("select[name='status'] option").EvaluateAllAsync<string[]>(
            "options => options.map(option => option.value).filter(Boolean)");
        await staffPage.GotoAsync($"{origin}/admin/orders/{orderId}");
        var updateStatuses=await staffPage.Locator("select[name='status'] option").EvaluateAllAsync<string[]>(
            "options => options.map(option => option.value).filter(Boolean)");
        Assert.Equal(7,updateStatuses.Length);
        Assert.Equal(filterStatuses,updateStatuses);
        await Assertions.Expect(staffPage.Locator("select[name='status'] option[value='Delivered']")).ToHaveJSPropertyAsync("disabled",true);
        await staffPage.GetByLabel("Update status").SelectOptionAsync("Ready");
        await staffPage.GetByRole(AriaRole.Button,new(){Name="Update order"}).ClickAsync();
        await Assertions.Expect(staffPage.Locator(".tracking-badges").GetByText("Ready",new(){Exact=true})).ToBeVisibleAsync();
        Assert.Equal("Ready",(await new OrderRepository(fixture.Store).Detail(orderId,null))?.Order.Status);

        await page.GetByRole(AriaRole.Link,new(){Name="View invoice"}).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading,new(){Name=$"Invoice BB-{orderId}"})).ToBeVisibleAsync();
        var pdf=await page.PdfAsync(new(){Format="A4"});
        Assert.StartsWith("%PDF",System.Text.Encoding.ASCII.GetString(pdf,0,4));
    }
    private static Task Quantity(ILocator area,string name,int quantity) =>
        Assertions.Expect(area.GetByRole(AriaRole.Group,new(){Name=$"Quantity for {name}",Exact=true}))
            .ToHaveTextAsync(new System.Text.RegularExpressions.Regex($@"^−\s*{quantity}\s*\+$"));
    private static async Task SetSession(IPage page,string origin,string ticket)
    {
        var setup=origin+"/browser-test-bootstrap";
        await page.RouteAsync(setup,route=>route.FulfillAsync(new()
        {
            Status=200,ContentType="text/plain",Body="Browser test session",
            Headers=new Dictionary<string,string>
            {
                ["Set-Cookie"]=$"__Host-brew-session={ticket}; Path=/; Secure; HttpOnly; SameSite=Lax"
            }
        }));
        await page.GotoAsync(setup);
        await page.UnrouteAsync(setup);
    }
}
