using BrewAndBite.Web.Models;
using Microsoft.Data.SqlClient;

namespace BrewAndBite.Web.Repositories;

public sealed class CartRepository(SqlStore db)
{
    internal static async Task<int> LockCart(SqlConnection c,SqlTransaction t,int user)
    {
        var id=await c.Scalar<int>("SELECT Id FROM Carts WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@user",t,("user",user));
        return id != 0 ? id : await c.Scalar<int>("INSERT Carts(UserId) OUTPUT inserted.Id VALUES(@user)",t,("user",user));
    }

    public async Task<Cart> Get(int user)
    {
        await using var c = await db.Open();
        var id=await c.Scalar<int>("SELECT Id FROM Carts WHERE UserId=@user",null,("user",user));
        return await ReadCart(c,null,id);
    }

    internal static async Task<Cart> ReadCart(SqlConnection c, SqlTransaction? t, int id, bool reserve=false)
    {
        var query=CatalogRepository.ProductSql.Replace("p.Version","p.Version,ci.Quantity");
        if(reserve) query=query.Replace("FROM Products p","FROM Products p WITH (UPDLOCK,ROWLOCK)");
        var lines=await c.Read(query+
            " JOIN CartItems ci ON ci.ProductId=p.Id AND ci.CartId=@id ORDER BY p.Id",
            r =>
            {
                var p = CatalogRepository.MapProduct(r);
                return new CartLine(p,r.GetInt32(11));
            },t,("id",id));
        var code=await c.Scalar<string>("SELECT CouponCode FROM Carts WHERE Id=@id",t,("id",id)) ?? "";
        var subtotal=lines.Sum(l=>l.Product.Price*l.Quantity);
        var settings=await CatalogRepository.ReadSettings(c,t);
        var coupon=code.Length>0 ? await FindCoupon(c,t,code) : null;
        var error=code.Length>0 ? CafeRules.CouponError(coupon,subtotal,DateTime.UtcNow) : null;
        return new(lines,code,CafeRules.Price(subtotal,settings.TaxRate,error is null ? coupon : null),error);
    }

    internal const string CouponSelect = """
        SELECT c.Id,c.Code,c.Kind,c.Value,c.Minimum,c.ExpiresAt,c.UsageLimit,c.Active,
               (SELECT COUNT(*) FROM CouponUsage u WHERE u.CouponId=c.Id)
        FROM Coupons c
        """;
    internal static Coupon MapCoupon(SqlDataReader r) => new(r.GetInt32(0),r.GetString(1),r.GetString(2),r.GetDecimal(3),
        r.GetDecimal(4),r.GetDateTime(5),r.GetInt32(6),r.GetBoolean(7),r.GetInt32(8));

    private static async Task<Coupon?> FindCoupon(SqlConnection c,SqlTransaction? t,string code)
    {
        if(t is not null)
            await c.Scalar<int>("SELECT Id FROM Coupons WITH(UPDLOCK,HOLDLOCK) WHERE Code=@code",t,("code",code));
        return (await c.Read(CouponSelect+" WHERE c.Code=@code",MapCoupon,t,("code",code))).SingleOrDefault();
    }

    public Task Set(int user,int product,int quantity,bool add) => db.Transaction(async (c,t)=>
    {
        if(quantity<0 || quantity>99 || (add && quantity==0)) throw new CafeException("Choose a quantity between 1 and 99.");
        var id=await LockCart(c,t,user);
        var target=quantity;
        if(add) target+=await c.Scalar<int>("SELECT Quantity FROM CartItems WHERE CartId=@id AND ProductId=@product",t,("id",id),("product",product));
        if(target==0)
            return await c.Execute("DELETE FROM CartItems WHERE CartId=@id AND ProductId=@product",t,("id",id),("product",product));
        var stock=await c.Scalar<int>("SELECT Stock FROM Products WHERE Id=@product AND Available=1 AND Archived=0",t,("product",product));
        if(target>99 || target>stock) throw new CafeException("The requested quantity is unavailable.");
        return await c.Execute("""
            UPDATE CartItems SET Quantity=@quantity WHERE CartId=@id AND ProductId=@product;
            IF @@ROWCOUNT=0 INSERT CartItems VALUES(@id,@product,@quantity);
            """,t,("id",id),("product",product),("quantity",target));
    });

    public Task Apply(int user,string? coupon) => db.Transaction(async (c,t)=>
    {
        var code=CafeRules.CouponCode(coupon,false);
        var id=await LockCart(c,t,user);
        await c.Execute("UPDATE Carts SET CouponCode=NULLIF(@code,'') WHERE Id=@id",t,("id",id),("code",code));
        var cart=await ReadCart(c,t,id);
        if(cart.CouponError is { } error) throw new CafeException(error);
        return id;
    });
}
