using System.Globalization;
using System.Text;
using BrewAndBite.Web.Models;
using BrewAndBite.Web.Repositories;
using BrewAndBite.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace BrewAndBite.Web.Controllers;

[Authorize(Policy="StaffAccess"),Route("manage")]
public sealed class AdminController(AdminRepository admin,AccountRepository accounts,OrderRepository orders) : CafeController
{
    [Authorize(Roles="Admin"), HttpPost("product"),RequestSizeLimit(2_200_000),RequestFormLimits(MultipartBodyLengthLimit=2_100_000)]
    public Task<IActionResult> Product([FromForm]ProductForm form) => Save("/admin/products",async()=>
    {
        byte[]? version=null;
        if(form.Id!=0)
        {
            if(form.Version?.Length!=16) throw new CafeException("Reopen the product before saving.");
            try { version=Convert.FromHexString(form.Version); }
            catch(FormatException) { throw new CafeException("Reopen the product before saving."); }
        }
        var image=await ImageUpload.Read(form.Image,HttpContext.RequestAborted);
        await admin.SaveProduct(Actor,form.Id,form.Category,form.Name,form.Description,form.Price,form.Stock,form.Available,form.Featured,image,version);
    },"Product saved.");

    [Authorize(Roles="Admin"),HttpPost("product/{id:int}/archive")]
    public Task<IActionResult> Archive(int id) => Save("/admin/products",()=>admin.ArchiveProduct(Actor,id),"Product archived.");

    [Authorize(Roles="Admin"),HttpPost("category")]
    public Task<IActionResult> Category([FromForm]int id,[FromForm]string name) =>
        Save("/admin/categories",()=>admin.SaveCategory(Actor,id,name),"Category saved.");

    [Authorize(Roles="Admin"),HttpPost("category/{id:int}/delete")]
    public Task<IActionResult> DeleteCategory(int id) => Save("/admin/categories",()=>admin.DeleteCategory(Actor,id),"Category deleted.");

    [Authorize(Roles="Admin"),HttpPost("customer/{id:int}/access")]
    public Task<IActionResult> Access(int id,[FromForm]bool enabled) =>
        Save($"/admin/customers/{id}",()=>accounts.Access(Actor,id,enabled),"Customer access updated.");

    [HttpPost("order/{id:int}/status")]
    public Task<IActionResult> Status(int id,[FromForm]string? status,[FromForm]bool cash,[FromForm]string? currentStatus) =>
        Save($"/admin/orders/{id}",()=>orders.ChangeStatus(Actor,id,status ?? "",cash,User.IsInRole("Admin"),currentStatus),"Order updated.");

    [Authorize(Roles="Admin"),HttpPost("coupon")]
    public Task<IActionResult> Coupon([FromForm]CouponForm f) =>
        Save("/admin/coupons",()=>admin.SaveCoupon(Actor,f.Id,f.Code,f.Kind,f.Value,f.Minimum,f.Expires,f.Limit,f.Active),"Coupon saved.");

    [Authorize(Roles="Admin"),HttpPost("settings")]
    public Task<IActionResult> Settings([FromForm]SettingsForm f) =>
        Save("/admin/settings",()=>admin.SaveSettings(Actor,new(f.Name,f.Address ?? "",f.Email ?? "",f.Phone ?? "",f.Tax,f.Stock,f.Offer ?? "")),"Settings saved.");

    [HttpGet("reports.csv")]
    public async Task<IActionResult> Report(DateTime? start,DateTime? end,string? group)
    {
        if(!ModelState.IsValid) return BadRequest("Enter a valid report period.");
        ReportPeriod range;
        try {range=ReportPeriod.From(start,end,group);}
        catch(CafeException ex){return BadRequest(ex.Message);}
        var rows=await admin.Sales(range.Start,range.End,range.Group);
        var products=await admin.Popular(range.Start,range.End);
        var customers=await admin.NewCustomers(range.Start,range.End);
        var csv=new StringBuilder("Date UTC,Orders,Completed orders,Cancelled orders,Paid payments,Revenue USD\r\n");
        foreach(var row in rows)
            csv.Append(CultureInfo.InvariantCulture,$"{row.Date:yyyy-MM-dd},{row.Orders},{row.Completed},{row.Cancelled},{row.Paid},{row.Revenue:0.00}\r\n");
        csv.Append(CultureInfo.InvariantCulture,$"\r\nNew customers,{customers}\r\n\r\nProduct,Units,Gross item sales USD\r\n");
        foreach(var product in products)
        {
            var name=product.Product;
            if(name.Length>0 && name[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n') name="'"+name;
            csv.Append(CultureInfo.InvariantCulture,$"\"{name.Replace("\"","\"\"")}\",{product.Units},{product.Sales:0.00}\r\n");
        }
        return File(Encoding.UTF8.GetBytes(csv.ToString()),"text/csv; charset=utf-8","brew-and-bite-sales.csv");
    }

    public sealed class ProductForm
    {
        public int Id{get;init;}
        public int Category{get;init;}
        public string Name{get;init;}="";
        public string Description{get;init;}="";
        [BindRequired] public decimal Price{get;init;}
        [BindRequired] public int Stock{get;init;}
        public bool Available{get;init;}
        public bool Featured{get;init;}
        public IFormFile? Image{get;init;}
        public string? Version{get;init;}
    }

    public sealed class CouponForm
    {
        public int Id{get;init;}
        public string Code{get;init;}="";
        public string Kind{get;init;}="";
        public decimal Value{get;init;}
        [BindRequired] public decimal Minimum{get;init;}
        public DateTime Expires{get;init;}
        public int Limit{get;init;}
        public bool Active{get;init;}
    }

    public sealed class SettingsForm
    {
        public string Name{get;init;}="";
        public string? Address{get;init;}
        public string? Email{get;init;}
        public string? Phone{get;init;}
        [BindRequired] public decimal Tax{get;init;}
        [BindRequired] public int Stock{get;init;}
        public string? Offer{get;init;}
    }
}
