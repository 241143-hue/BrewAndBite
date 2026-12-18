using BrewAndBite.Web.Models;
using BrewAndBite.Web.Repositories;
using BrewAndBite.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BrewAndBite.Web.Controllers;

[Authorize, Route("invoices")]
public sealed class InvoiceController(OrderRepository orders,CatalogRepository catalog) : Controller
{
    [HttpGet("{id:int}/pdf")]
    public async Task<IActionResult> Pdf(int id)
    {
        var canManage=User.IsInRole("Admin") || User.IsInRole("Staff");
        var detail=await orders.Detail(id,canManage?null:User.UserId());
        if(detail is null) return NotFound();
        Response.Headers.CacheControl="private, no-store";
        return File(InvoicePdf.Create(detail,await catalog.Settings()),"application/pdf",$"invoice-{detail.Order.Number}.pdf");
    }
}
