using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using BrewAndBite.Web.Models;
using BrewAndBite.Web.Repositories;

namespace BrewAndBite.Tests;

public sealed class SqlWorkflowTests(SqlFixture fixture) : IClassFixture<SqlFixture>
{
    [SqlFact]
    public async Task CashDeliveryReservesStockAndCreatesInvoiceTrackedPaymentAndReview()
    {
        var catalog=new CatalogRepository(fixture.Store);
        var carts=new CartRepository(fixture.Store);
        var orders=new OrderRepository(fixture.Store);
        var reports=new AdminRepository(fixture.Store);
        var customer=await fixture.Account();
        var other=await fixture.Account();
        var staff=await fixture.Account("Staff");
        var product=(await catalog.Products()).First();
        await carts.Set(customer.Id,product.Id,2,true);
        var input=new CheckoutInput("Pat Customer","+1 202-555-0110","Delivery","15 High Street",33.123456m,73.654321m,
            "Side entrance","Cash",Guid.NewGuid());
        var id=await orders.Create(customer,input);
        Assert.Equal(id,await orders.Create(customer,input));
        Assert.Empty((await carts.Get(customer.Id)).Lines);
        Assert.Equal(product.Stock-2,(await catalog.Product(product.Id))!.Stock);
        Assert.Null(await orders.Detail(id,other.Id));
        await Assert.ThrowsAsync<CafeException>(()=>orders.ChangeStatus(staff.Id,id,"Delivered"));
        await orders.ChangeStatus(staff.Id,id,"Accepted");
        await orders.ChangeStatus(staff.Id,id,"Preparing");
        await orders.ChangeStatus(staff.Id,id,"Ready");
        await orders.ChangeStatus(staff.Id,id,"Out for Delivery");
        await Assert.ThrowsAsync<CafeException>(()=>orders.ChangeStatus(staff.Id,id,"Delivered"));
        await orders.ChangeStatus(staff.Id,id,"",cashPaid:true);
        await orders.ChangeStatus(staff.Id,id,"Delivered");
        await Assert.ThrowsAsync<CafeException>(()=>orders.Review(other.Id,id,product.Id,5,"Unowned order"));
        await orders.Review(customer.Id,id,product.Id,5,"A lovely coffee.");
        var detail=(await orders.Detail(id,customer.Id))!;
        Assert.Equal("Paid",detail.Order.PaymentStatus);
        Assert.Equal("Delivered",detail.Order.Status);
        Assert.Equal(input.Address,detail.Order.Address);
        Assert.Equal(input.Longitude,detail.Order.Longitude);
        Assert.Equal(5,Assert.Single(detail.Items).Rating);
        Assert.NotEqual(default,detail.InvoicedAt);
        Assert.Equal(6,detail.Timeline.Count);
        Assert.Contains(await orders.Notices(customer.Id),n=>!n.Seen && n.Message.Contains("Cash payment"));
        await orders.MarkRead(customer.Id);
        Assert.All(await orders.Notices(customer.Id),n=>Assert.True(n.Seen));
        Assert.Contains(await reports.Sales(DateTime.UtcNow.Date,DateTime.UtcNow.Date.AddDays(1),"day"),s=>s.Revenue>=detail.Order.Total);
    }

    [SqlFact]
    public async Task AdminCrudAndCouponReservationRespectRelationshipsAndRestoreOnCancellation()
    {
        var catalog=new CatalogRepository(fixture.Store);
        var carts=new CartRepository(fixture.Store);
        var orders=new OrderRepository(fixture.Store);
        var admin=new AdminRepository(fixture.Store);
        var manager=await fixture.Account("Admin");
        var customer=await fixture.Account();
        var second=await fixture.Account();
        var tag=Guid.NewGuid().ToString("N")[..8];
        var category=await admin.SaveCategory(manager.Id,0,"Test category "+tag);
        await admin.SaveCategory(manager.Id,category,"Renamed "+tag);
        var product=await admin.SaveProduct(manager.Id,0,category,"Test product "+tag,"Test description",5.50m,2,true,false,
            new BrewAndBite.Web.Services.ProductPhoto("image/png",[1,2,3]),null);
        Assert.Equal(new byte[]{1,2,3},(await catalog.Photo(product,false))!.Bytes);
        var version=(await catalog.Product(product))!.Version;
        await admin.SaveProduct(manager.Id,product,category,"Edited "+tag,"Test description",5.25m,2,true,true,null,version);
        await Assert.ThrowsAsync<CafeException>(()=>admin.SaveProduct(manager.Id,product,category,"Stale "+tag,"Test description",6,2,true,false,null,version));
        await Assert.ThrowsAsync<CafeException>(()=>admin.DeleteCategory(manager.Id,category));
        var code=$"SAVE-{tag}";
        await admin.SaveCoupon(manager.Id,0,code,"Fixed",1,5,DateTime.UtcNow.AddDays(1),1,true);
        await carts.Set(customer.Id,product,1,true);
        await carts.Apply(customer.Id,code);
        await carts.Set(second.Id,product,1,true);
        await carts.Apply(second.Id,code);
        var input=new CheckoutInput("Test Buyer","03001234567","Takeaway","",null,null,"","Cash",Guid.NewGuid());
        var first=await orders.Create(customer,input);
        await Assert.ThrowsAsync<CafeException>(()=>orders.Create(second,input));
        Assert.Equal(1,(await catalog.Product(product))!.Stock);
        await Assert.ThrowsAsync<CafeException>(()=>orders.ChangeStatus(manager.Id,first,"Out for Delivery",isAdmin:true));
        await Assert.ThrowsAsync<CafeException>(()=>orders.ChangeStatus(manager.Id,first,"Delivered",isAdmin:true));
        await orders.ChangeStatus(manager.Id,first,"Ready",isAdmin:true,expectedStatus:"Pending");
        await Assert.ThrowsAsync<CafeException>(()=>orders.ChangeStatus(manager.Id,first,"Preparing",isAdmin:true,expectedStatus:"Pending"));
        await orders.ChangeStatus(manager.Id,first,"Pending",isAdmin:true,expectedStatus:"Ready");
        await orders.ChangeStatus(manager.Id,first,"Cancelled",isAdmin:true);
        await Assert.ThrowsAsync<CafeException>(()=>orders.ChangeStatus(manager.Id,first,"Pending",isAdmin:true));
        Assert.Equal(2,(await catalog.Product(product))!.Stock);
        Assert.Equal(0,(await admin.Coupons()).Single(c=>c.Code==code.ToUpperInvariant()).Uses);
        var retry=await orders.Create(second,input);
        Assert.NotEqual(first,retry);
        Assert.Equal(1,(await admin.Coupons()).Single(c=>c.Code==code.ToUpperInvariant()).Uses);
        await admin.ArchiveProduct(manager.Id,product);
        Assert.Null(await catalog.Product(product));
        Assert.Null(await catalog.Photo(product,false));
        var unused=await admin.SaveCategory(manager.Id,0,"Unused "+tag);
        await admin.DeleteCategory(manager.Id,unused);
        Assert.DoesNotContain(await catalog.Categories(),c=>c.Id==unused);
        Assert.Contains(await admin.Activity(),log=>log.Action.Contains("archived"));
    }

    [SqlFact]
    public async Task SignedStripeEventUsesStoredAmountAndRequestCorrelationAndIsIdempotent()
    {
        var customer=await fixture.Account();
        var catalog=new CatalogRepository(fixture.Store);
        var carts=new CartRepository(fixture.Store);
        var orders=new OrderRepository(fixture.Store);
        var product=(await catalog.Products()).First(p=>p.InStock);
        var request=Guid.NewGuid();
        await carts.Set(customer.Id,product.Id,1,true);
        var order=await orders.Create(customer,new("Stripe Buyer","03001234567","Takeaway","",null,null,"","Stripe",request));
        var detail=(await orders.Detail(order,customer.Id))!;
        var cents=decimal.ToInt64(detail.Order.Total*100);
        using var site=fixture.Site();
        using var client=site.Client();

        using var invalid=await Send("evt_invalid",cents,request,"not-a-signature");
        Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
        using var amountMismatch=await Send("evt_badamount",cents+1,request);
        Assert.Equal(HttpStatusCode.OK,amountMismatch.StatusCode);
        using var wrongOrder=await Send("evt_badrequest",cents,Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK,wrongOrder.StatusCode);
        Assert.Equal("Pending",(await orders.Detail(order,customer.Id))!.Order.PaymentStatus);
        using var buyer=site.Client(customer);
        await HasStatus(buyer,$"/orders/{order}?payment=returned",HttpStatusCode.OK);
        Assert.Equal("Pending",(await orders.Detail(order,customer.Id))!.Order.PaymentStatus);
        using var paid=await Send("evt_paid",cents,request);
        Assert.Equal(HttpStatusCode.OK,paid.StatusCode);
        using var duplicate=await Send("evt_paid",cents,request);
        Assert.Equal(HttpStatusCode.OK,duplicate.StatusCode);
        Assert.Equal("Paid",(await orders.Detail(order,customer.Id))!.Order.PaymentStatus);
        Assert.Single(await orders.Notices(customer.Id),n=>n.Message=="Online payment confirmed.");
        using var lateExpiration=await Send("evt_late_expiration",cents,request,eventType:"checkout.session.expired");
        Assert.Equal(HttpStatusCode.OK,lateExpiration.StatusCode);
        Assert.Equal("Paid",(await orders.Detail(order,customer.Id))!.Order.PaymentStatus);

        var reserved=(await catalog.Product(product.Id))!.Stock;
        await carts.Set(customer.Id,product.Id,1,true);
        request=Guid.NewGuid();
        order=await orders.Create(customer,new("Stripe Buyer","03001234567","Takeaway","",null,null,"","Stripe",request));
        using var expired=await Send("evt_expired",cents,request,eventType:"checkout.session.expired");
        Assert.Equal(HttpStatusCode.OK,expired.StatusCode);
        var cancelled=(await orders.Detail(order,customer.Id))!.Order;
        Assert.Equal("Cancelled",cancelled.Status);
        Assert.Equal("Cancelled",cancelled.PaymentStatus);
        Assert.Equal(reserved,(await catalog.Product(product.Id))!.Stock);

        async Task<HttpResponseMessage> Send(string eventId,long amount,Guid guid,string? badSignature=null,string eventType="checkout.session.completed")
        {
            var body=System.Text.Json.JsonSerializer.Serialize(new
            {
                id=eventId, @object="event", type=eventType, livemode=false,
                data=new { @object=new { id=$"cs_test_{order}", @object="checkout.session",mode="payment",
                    payment_status=eventType=="checkout.session.completed"?"paid":"unpaid",currency="usd", amount_total=amount,client_reference_id=order.ToString(),
                    payment_intent="pi_test",metadata=new { brewOrder=order.ToString(),brewRequest=guid.ToString("N") } } }
            });
            var timestamp=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var hash=HMACSHA256.HashData(Encoding.UTF8.GetBytes(SqlFixture.WebhookSecret),Encoding.UTF8.GetBytes($"{timestamp}.{body}"));
            using var message=new HttpRequestMessage(HttpMethod.Post,"/webhooks/stripe"){Content=new StringContent(body,Encoding.UTF8,"application/json")};
            message.Headers.Add("Stripe-Signature",badSignature ?? $"t={timestamp},v1={Convert.ToHexStringLower(hash)}");
            return await client.SendAsync(message);
        }
    }

    [SqlFact]
    public async Task HttpRoutesCheckRolesOwnershipCsrfAndCurrentAccountAccess()
    {
        var customer=await fixture.Account();
        var admin=await fixture.Account("Admin");
        var staff=await fixture.Account("Staff");
        var catalog=new CatalogRepository(fixture.Store);
        var carts=new CartRepository(fixture.Store);
        var orders=new OrderRepository(fixture.Store);
        var product=(await catalog.Products()).First(p=>p.InStock);
        await carts.Set(customer.Id,product.Id,1,true);
        var id=await orders.Create(customer,new("Customer","03001234567","Dine-in","",null,null,"","Cash",Guid.NewGuid()));
        using var site=fixture.Site();
        using var publicClient=site.Client();
        using var customerClient=site.Client(customer);
        using var adminClient=site.Client(admin);
        using var staffClient=site.Client(staff);

        await HasStatus(publicClient,"/",HttpStatusCode.OK);
        await HasStatus(publicClient,"/menu",HttpStatusCode.OK);
        await HasStatus(publicClient,"/cart",HttpStatusCode.Redirect);
        await HasStatus(publicClient,"/no-such-page",HttpStatusCode.NotFound);
        await HasStatus(customerClient,"/admin",HttpStatusCode.Redirect);
        await HasStatus(customerClient,$"/invoices/{id}",HttpStatusCode.OK);
        using var pdf=await customerClient.GetAsync($"/invoices/{id}/pdf");
        Assert.Equal(HttpStatusCode.OK,pdf.StatusCode);
        Assert.Equal("application/pdf",pdf.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF",Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync(),0,4));
        var other=await fixture.Account();
        using var otherClient=site.Client(other);
        await HasStatus(otherClient,$"/orders/{id}",HttpStatusCode.NotFound);
        await HasStatus(otherClient,$"/invoices/{id}",HttpStatusCode.NotFound);
        await HasStatus(otherClient,$"/invoices/{id}/pdf",HttpStatusCode.NotFound);
        await HasStatus(staffClient,"/admin",HttpStatusCode.OK);
        await HasStatus(staffClient,"/admin/products",HttpStatusCode.Redirect);
        await HasStatus(adminClient,"/admin/products",HttpStatusCode.OK);
        using var missingCsrf=await adminClient.PostAsJsonAsync("/manage/category",new{name="Invalid"});
        Assert.Equal(HttpStatusCode.BadRequest,missingCsrf.StatusCode);
        using var csv=await adminClient.GetAsync("/manage/reports.csv");
        Assert.Equal(HttpStatusCode.OK,csv.StatusCode);
        Assert.Contains("Revenue USD",await csv.Content.ReadAsStringAsync());
        await new AccountRepository(fixture.Store).Access(admin.Id,customer.Id,false);
        await HasStatus(customerClient,"/dashboard",HttpStatusCode.Redirect);
    }

    [SqlFact]
    public async Task ConcurrentCheckoutsCannotOversellTheLastItem()
    {
        var admin=await fixture.Account("Admin");
        var first=await fixture.Account();
        var second=await fixture.Account();
        var management=new AdminRepository(fixture.Store);
        var category=await management.SaveCategory(admin.Id,0,"Concurrent checkout fixture");
        var product=await management.SaveProduct(admin.Id,0,category,"Last item fixture","One unit available",3,1,true,false,null,null);
        var carts=new CartRepository(fixture.Store);
        var orders=new OrderRepository(fixture.Store);
        await carts.Set(first.Id,product,1,true);
        await carts.Set(second.Id,product,1,true);
        var results=await Task.WhenAll(Attempt(first),Attempt(second));
        Assert.Single(results,id=>id.HasValue);
        Assert.Equal(0,(await new CatalogRepository(fixture.Store).Product(product))!.Stock);
        Assert.Single(await orders.List(null,"fixture"),order=>order.Id==results.Single(id=>id.HasValue));

        async Task<int?> Attempt(Account user)
        {
            try {return await orders.Create(user,new("Concurrency fixture","03001234567","Takeaway","",null,null,"","Cash",Guid.NewGuid()));}
            catch(CafeException ex) when(ex.Message.Contains("available quantity")) {return null;}
        }
    }

    [SqlFact]
    public async Task ConfiguredCheckoutRendersStripeAndAddressSearchControls()
    {
        var customer=await fixture.Account();
        var product=(await new CatalogRepository(fixture.Store).Products()).First(p=>p.InStock);
        await new CartRepository(fixture.Store).Set(customer.Id,product.Id,1,true);
        using var site=new TestSite(fixture.Connection,CheckoutConfigured:true);
        using var http=site.Client(customer);
        using var response=await http.GetAsync("/checkout");
        response.EnsureSuccessStatusCode();
        var html=await response.Content.ReadAsStringAsync();
        Assert.Contains("Continue to Stripe Checkout in test mode.",html);
        Assert.Contains("value=\"Stripe\"",html);
        Assert.DoesNotContain("value=\"Stripe\" disabled",html);
        Assert.Contains("data-find-address",html);
        Assert.Contains("data-maps-key=\"fixture-browser-key\"",html);
        Assert.DoesNotContain("sk_test_ui_only_fixture",html);
    }

    private static async Task HasStatus(HttpClient client,string path,HttpStatusCode expected)
    {
        using var result=await client.GetAsync(path);
        Assert.True(expected==result.StatusCode,$"Expected {expected} for {path}, received {result.StatusCode}. {await result.Content.ReadAsStringAsync()}");
    }
}
