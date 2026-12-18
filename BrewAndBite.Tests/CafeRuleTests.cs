using BrewAndBite.Web.Models;
using BrewAndBite.Web.Services;
using Microsoft.AspNetCore.Http;

namespace BrewAndBite.Tests;

public sealed class CafeRuleTests
{
    [Fact]
    public void DiscountPrecedesTaxAndTotalRoundsToCents()
    {
        var coupon=new Coupon(1,"SAVE","Percent",15,0,DateTime.UtcNow.AddDays(1),1,true,0);
        Assert.Equal(new Totals(10.35m,0.70m,1.55m,9.50m),CafeRules.Price(10.35m,8,coupon));
        Assert.Equal(0,CafeRules.Price(10.35m,8,coupon with {Kind="Fixed",Value=100}).Total);
    }

    [Fact]
    public void CouponRejectsExpiryMinimumAndUsageLimit()
    {
        var now=DateTime.UtcNow;
        var valid=new Coupon(1,"SAVE","Fixed",2,10,now.AddDays(1),1,true,0);
        Assert.Null(CafeRules.CouponError(valid,10,now));
        Assert.NotNull(CafeRules.CouponError(valid,9.99m,now));
        Assert.NotNull(CafeRules.CouponError(valid with { ExpiresAt=now },10,now));
        Assert.NotNull(CafeRules.CouponError(valid with { Uses=1 },10,now));
        Assert.NotNull(CafeRules.CouponError(valid with { Active=false },10,now));
    }

    [Theory]
    [InlineData("Pending","Delivery","Stripe","Pending",null)]
    [InlineData("Pending","Delivery","Stripe","Paid","Accepted")]
    [InlineData("Ready","Delivery","Cash","Pending","Out for Delivery")]
    [InlineData("Ready","Dine-in","Cash","Pending",null)]
    [InlineData("Ready","Takeaway","Cash","Paid","Delivered")]
    [InlineData("Ready","Delivery","Cash","Paid","Out for Delivery")]
    [InlineData("Out for Delivery","Delivery","Stripe","Paid","Delivered")]
    [InlineData("Cancelled","Takeaway","Cash","Cancelled",null)]
    public void StatusTransitionsRequireFulfillmentAndPayment(string status,string fulfillment,string method,string payment,string? next)
    {
        Assert.Equal(next is null?Array.Empty<string>():[next],CafeRules.Next(status,fulfillment,method,payment));
    }

    [Fact]
    public void ReportThroughDateIncludesTheFullDay()
    {
        var day=new DateTime(2026,5,1);
        Assert.Equal(new ReportPeriod(day,day.AddDays(1),"week"),ReportPeriod.From(day,day,"week"));
        Assert.Throws<CafeException>(()=>ReportPeriod.From(day,day.AddDays(-1),"year"));
    }

    [Fact]
    public async Task ImageUploadRejectsNonImagesEvenWithAnImageExtension()
    {
        await using var content=new MemoryStream("<svg onload='alert(1)'></svg>"u8.ToArray());
        var file=new FormFile(content,0,content.Length,"image","photo.png"){Headers=new HeaderDictionary(),ContentType="image/png"};
        await Assert.ThrowsAsync<CafeException>(()=>ImageUpload.Read(file,CancellationToken.None));
    }

    [Fact]
    public void ContactNumberAllowsInternationalFormatting()
    {
        Assert.Equal("+92 123-456789",CafeRules.Phone(" +92 123-456789 ",true));
        Assert.Equal("1234567",CafeRules.Phone("1234567",true));
        Assert.Equal("+123456789012345",CafeRules.Phone("+123456789012345",true));
        Assert.Empty(CafeRules.Phone(" ",false));
        Assert.Throws<CafeException>(()=>CafeRules.Phone("",true));
        Assert.Throws<CafeException>(()=>CafeRules.Phone("123456",true));
        Assert.Throws<CafeException>(()=>CafeRules.Phone("1234567890123456",true));
        Assert.Throws<CafeException>(()=>CafeRules.Phone("0300+1234567",true));
        Assert.Throws<CafeException>(()=>CafeRules.Phone("no phone",true));
        Assert.Equal("0313 2453633",CafeRules.Phone("0313 2453633",true));
        Assert.Equal("+92 313 2453633",CafeRules.Phone("+92 313 2453633",true));
        Assert.Equal("0092 313 2453633",CafeRules.Phone("0092 313 2453633",true));
        Assert.Throws<CafeException>(()=>CafeRules.Phone("0313245363333",true));
        Assert.Throws<CafeException>(()=>CafeRules.Phone("0313245363",true));
        Assert.Throws<CafeException>(()=>CafeRules.Phone("+92 313 24536333",true));
        Assert.Throws<CafeException>(()=>CafeRules.Phone("+92 0313 2453633",true));
    }
}
