using BrewAndBite.Web.Repositories;
using BrewAndBite.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace BrewAndBite.Web.Controllers;

[Route("media/products")]
public sealed class ProductImageController(CatalogRepository catalog) : Controller
{
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Show(int id)
    {
        var photo=await catalog.Photo(id,User.IsInRole("Admin") || User.IsInRole("Staff"));
        return photo is null ? NotFound() : File(photo.Bytes,photo.Type);
    }
}
