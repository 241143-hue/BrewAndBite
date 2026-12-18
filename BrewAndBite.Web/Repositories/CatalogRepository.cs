using BrewAndBite.Web.Models;
using Microsoft.Data.SqlClient;

namespace BrewAndBite.Web.Repositories;

public sealed class CatalogRepository(SqlStore db)
{
    internal const string ProductSql = """
        SELECT p.Id,p.CategoryId,c.Name,p.Name,p.Description,p.Price,p.Stock,p.Available,p.Featured,COALESCE(i.Url,''),p.Version
        FROM Products p JOIN Categories c ON c.Id=p.CategoryId LEFT JOIN ProductImages i ON i.ProductId=p.Id
        """;
    internal static Product MapProduct(SqlDataReader r) => new(r.GetInt32(0),r.GetInt32(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetDecimal(5),r.GetInt32(6),r.GetBoolean(7),r.GetBoolean(8),r.GetString(9),r.GetFieldValue<byte[]>(10));

    public async Task<List<Product>> Products(int category = 0, string search = "", bool staff = false)
    {
        await using var c = await db.Open();
        return await c.Read(ProductSql + """
             WHERE p.Archived=0 AND (@staff=1 OR p.Available=1) AND (@category=0 OR p.CategoryId=@category)
             AND (@search='' OR CHARINDEX(@search,p.Name)>0) ORDER BY p.Featured DESC,p.Name
            """, MapProduct, null, ("category",category),("search",search),("staff",staff));
    }

    public async Task<Product?> Product(int id, bool staff = false)
    {
        await using var c = await db.Open();
        return (await c.Read(ProductSql + " WHERE p.Id=@id AND p.Archived=0 AND (@staff=1 OR p.Available=1)", MapProduct, null, ("id",id),("staff",staff))).SingleOrDefault();
    }

    public async Task<List<Category>> Categories()
    {
        await using var c = await db.Open();
        return await c.Read("SELECT Id,Name FROM Categories ORDER BY Name", r => new Category(r.GetInt32(0),r.GetString(1)));
    }

    public async Task<CafeSettings> Settings()
    {
        await using var c = await db.Open();
        return await ReadSettings(c);
    }

    internal static async Task<CafeSettings> ReadSettings(SqlConnection c, SqlTransaction? t = null) =>
        (await c.Read("SELECT Name,Address,Email,Phone,TaxRate,LowStock,Offer FROM CafeSettings WHERE Id=1",
            r => new CafeSettings(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetDecimal(4),r.GetInt32(5),r.GetString(6)),t)).Single();

    public async Task<List<int>> BestSellers()
    {
        await using var c = await db.Open();
        return await c.Read("""
            SELECT TOP(3) i.ProductId FROM OrderItems i JOIN Orders o ON o.Id=i.OrderId
            JOIN Payments py ON py.OrderId=o.Id JOIN Products p ON p.Id=i.ProductId
            WHERE o.Status<>'Cancelled' AND py.Status='Paid' AND p.Archived=0 AND p.Available=1
            GROUP BY i.ProductId ORDER BY SUM(CONVERT(bigint,i.Quantity)) DESC,i.ProductId
            """,r=>r.GetInt32(0));
    }

    public async Task<List<Review>> Testimonials()
    {
        await using var c = await db.Open();
        return await c.Read("""
            SELECT TOP(3) o.CustomerName,i.Name,r.Stars,r.Comment FROM Reviews r JOIN Orders o ON o.Id=r.OrderId
            JOIN OrderItems i ON i.OrderId=r.OrderId AND i.ProductId=r.ProductId WHERE r.Stars>=4 AND r.Comment<>'' ORDER BY r.Id DESC
            """,r=>new Review(r.GetString(0).Split(' ')[0],r.GetString(1),r.GetInt32(2),r.GetString(3)));
    }
    public async Task<BrewAndBite.Web.Services.ProductPhoto?> Photo(int id,bool staff)
    {
        await using var c=await db.Open();
        return (await c.Read("""
            SELECT i.MediaType,i.Content FROM ProductImages i JOIN Products p ON p.Id=i.ProductId
            WHERE p.Id=@id AND i.Content IS NOT NULL AND (@staff=1 OR (p.Available=1 AND p.Archived=0))
            """,r=>new BrewAndBite.Web.Services.ProductPhoto(r.GetString(0),r.GetFieldValue<byte[]>(1)),null,("id",id),("staff",staff))).SingleOrDefault();
    }
}
