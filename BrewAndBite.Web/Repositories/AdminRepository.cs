using BrewAndBite.Web.Models;
using Microsoft.Data.SqlClient;

namespace BrewAndBite.Web.Repositories;

public sealed class AdminRepository(SqlStore db)
{
    public Task<int> SaveProduct(int actor,int id,int category,string name,string description,decimal price,int stock,bool available,bool featured,BrewAndBite.Web.Services.ProductPhoto? image, byte[]? version) =>
        Change(actor,$"Product {name} saved",async(c,t)=>
        {
            name=CafeRules.Required(name,120,"the product name");
            description=CafeRules.Required(description,1000,"the product description");
            if(price is <0.50m or >9999999m || price!=CafeRules.Round(price) || stock is <0 or >900000)
                throw new CafeException("Enter a price of at least $0.50 with up to two decimals and stock from 0 to 900,000.");
            if(await c.Scalar<int>("SELECT COUNT(*) FROM Categories WHERE Id=@id",t,("id",category))==0)
                throw new CafeException("Choose an existing category.");
            (string,object?)[] args=[("id",id),("category",category),("name",name),("description",description),("price",price),
                ("stock",stock),("available",available),("featured",featured),("version",version)];
            var productId=id;
            if(productId==0) productId=await c.Scalar<int>("""
                INSERT Products(CategoryId,Name,Description,Price,Stock,Available,Featured) OUTPUT inserted.Id
                VALUES(@category,@name,@description,@price,@stock,@available,@featured)
                """,t,args);
            else if(await c.Execute("""
                UPDATE Products SET CategoryId=@category,Name=@name,Description=@description,Price=@price,Stock=@stock,
                Available=@available,Featured=@featured,UpdatedAt=SYSUTCDATETIME() WHERE Id=@id AND Archived=0 AND Version=@version
                """,t,args)==0) throw new CafeException("This product changed while you were editing. Open it again and retry.");
            if(image is not null) await c.Execute("""
                UPDATE ProductImages SET Url=@url, Content=@content, MediaType=@type WHERE ProductId=@id;
                IF @@ROWCOUNT=0 INSERT ProductImages(ProductId,Url,Content,MediaType) VALUES(@id,@url,@content,@type);
                """,t,("id",productId),("url",$"/media/products/{productId}"),("content",image.Bytes),("type",image.Type));
            return productId;
        });

    public Task<int> ArchiveProduct(int actor,int id) => Change(actor,$"Product {id} archived",async(c,t)=>
    {
        var changed=await c.Execute("UPDATE Products SET Archived=1,Available=0,UpdatedAt=SYSUTCDATETIME() WHERE Id=@id AND Archived=0",t,("id",id));
        if(changed==0) throw new CafeException("Product was not found.");
        return id;
    });

    public Task<int> SaveCategory(int actor,int id,string name) => Change(actor,"Category saved",async(c,t)=>
    {
        name=CafeRules.Required(name,80,"the category name");
        if(await c.Scalar<int>("SELECT COUNT(*) FROM Categories WITH(UPDLOCK,HOLDLOCK) WHERE Name=@name AND Id<>@id",t,("name",name),("id",id))>0)
            throw new CafeException("A category already uses this name.");
        if(id==0) return await c.Scalar<int>("INSERT Categories(Name) OUTPUT inserted.Id VALUES(@name)",t,("name",name));
        if(await c.Execute("UPDATE Categories SET Name=@name WHERE Id=@id",t,("id",id),("name",name))==0)
            throw new CafeException("Category was not found.");
        return id;
    });

    public Task<int> DeleteCategory(int actor,int id) => Change(actor,$"Category {id} deleted",async(c,t)=>
    {
        if(await c.Scalar<int>("SELECT COUNT(*) FROM Products WHERE CategoryId=@id",t,("id",id))>0)
            throw new CafeException("Move products out of this category before deleting it. Archived products also retain their category.");
        if(await c.Execute("DELETE Categories WHERE Id=@id",t,("id",id))==0) throw new CafeException("Category was not found.");
        return id;
    });

    public async Task<List<Coupon>> Coupons()
    {
        await using var c=await db.Open();
        return await c.Read(CartRepository.CouponSelect+" ORDER BY c.Code",CartRepository.MapCoupon);
    }

    public Task<int> SaveCoupon(int actor,int id,string code,string kind,decimal value,decimal minimum,DateTime expires,int limit,bool active) =>
        Change(actor,"Coupon saved",async(c,t)=>
        {
            code=CafeRules.CouponCode(code,true);
            if(kind is not ("Percent" or "Fixed") ||
               value is <=0 or >9999999999.99m || (kind=="Percent" && value>100) || minimum is <0 or >9999999999.99m ||
               value!=CafeRules.Round(value) || minimum!=CafeRules.Round(minimum) || expires.Year is <2000 or >2099 || limit<=0)
                throw new CafeException("Check the code, discount, minimum, expiry and usage limit.");
            if(await c.Scalar<int>("SELECT COUNT(*) FROM Coupons WITH(UPDLOCK,HOLDLOCK) WHERE Code=@code AND Id<>@id",t,("code",code),("id",id))>0)
                throw new CafeException("This code is already in use.");
            (string,object?)[] args=[("id",id),("code",code),("kind",kind),("value",value),("minimum",minimum),("expires",expires),("limit",limit),("active",active)];
            if(id==0) return await c.Scalar<int>("""
                INSERT Coupons(Code,Kind,Value,Minimum,ExpiresAt,UsageLimit,Active) OUTPUT inserted.Id
                VALUES(@code,@kind,@value,@minimum,@expires,@limit,@active)
                """,t,args);
            if(await c.Execute("""
                UPDATE Coupons SET Code=@code,Kind=@kind,Value=@value,Minimum=@minimum,ExpiresAt=@expires,UsageLimit=@limit,Active=@active WHERE Id=@id
                """,t,args)==0) throw new CafeException("Coupon was not found.");
            return id;
        });

    public Task<int> SaveSettings(int actor,CafeSettings input) => Change(actor,"Café settings updated",async(c,t)=>
    {
        if(input.TaxRate is <0 or >100 || input.TaxRate!=CafeRules.Round(input.TaxRate) || input.LowStock is <0 or >900000)
            throw new CafeException("Check the tax rate and stock threshold.");
        var email=CafeRules.Optional(input.Email,320,"Email");
        if(email.Length>0 && (!System.Net.Mail.MailAddress.TryCreate(email,out var address) || address.Address!=email))
            throw new CafeException("Enter a valid contact email.");
        return await c.Execute("""
            UPDATE CafeSettings SET Name=@name,Address=@address,Email=@email,Phone=@phone,TaxRate=@tax,LowStock=@stock,Offer=@offer WHERE Id=1
            """,t,("name",CafeRules.Required(input.Name,100,"the café name")),("address",CafeRules.Optional(input.Address,300,"Address")),
            ("email",email),("phone",CafeRules.Phone(input.Phone,false)),("tax",input.TaxRate),("stock",input.LowStock),
            ("offer",CafeRules.Optional(input.Offer,220,"Offer")));
    });

    private Task<int> Change(int actor,string action,Func<SqlConnection,SqlTransaction,Task<int>> change)=>db.Transaction(async(c,t)=>
    {
        var result=await change(c,t);
        await c.Audit(t,actor,CafeRules.Optional(action,300,"Action"));
        return result;
    });

    public async Task<Dashboard> Dashboard()
    {
        await using var c=await db.Open();
        return (await c.Read("""
            SELECT (SELECT COUNT(*) FROM UserRoles ur JOIN Roles r ON r.Id=ur.RoleId WHERE r.Name='Customer'),
            (SELECT COUNT(*) FROM Products WHERE Archived=0),COUNT(*),
            COUNT(CASE WHEN o.Status='Pending' THEN 1 END),COUNT(CASE WHEN o.Status='Delivered' THEN 1 END),
            COUNT(CASE WHEN p.Status='Paid' THEN 1 END),COALESCE(SUM(CASE WHEN p.Status='Paid' THEN p.Amount END),0)
            FROM Orders o JOIN Payments p ON p.OrderId=o.Id;
            """,r=>new Dashboard(r.GetInt32(0),r.GetInt32(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),r.GetInt32(5),r.GetDecimal(6)))).Single();
    }

    public async Task<List<SalesPoint>> Sales(DateTime start,DateTime end,string group)
    {
        await using var c=await db.Open();
        return await c.Read("""
            WITH metrics AS (
                SELECT CASE @group WHEN 'year' THEN DATEFROMPARTS(YEAR(v.Date),1,1)
                 WHEN 'month' THEN DATEFROMPARTS(YEAR(v.Date),MONTH(v.Date),1)
                 WHEN 'week' THEN DATEADD(day,-((DATEDIFF(day,CONVERT(date,'19000101'),v.Date)%7+7)%7),CONVERT(date,v.Date))
                 ELSE CONVERT(date,v.Date) END AS Bucket,v.Orders,v.Completed,v.Cancelled,v.Paid,v.Revenue
                FROM (
                    SELECT CreatedAt AS Date,1 AS Orders,CASE WHEN Status='Delivered' THEN 1 ELSE 0 END AS Completed,
                        CASE WHEN Status='Cancelled' THEN 1 ELSE 0 END AS Cancelled,0 AS Paid,CONVERT(decimal(16,2),0) AS Revenue
                    FROM Orders WHERE CreatedAt>=@start AND CreatedAt<@end
                    UNION ALL
                    SELECT UpdatedAt,0,0,0,1,Amount FROM Payments WHERE Status='Paid' AND UpdatedAt>=@start AND UpdatedAt<@end
                ) v
            )
            SELECT Bucket,SUM(Orders),SUM(Completed),SUM(Cancelled),SUM(Paid),SUM(Revenue) FROM metrics GROUP BY Bucket ORDER BY Bucket
            """,r=>new SalesPoint(r.GetDateTime(0),r.GetInt32(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),r.GetDecimal(5)),null,
            ("start",start),("end",end),("group",group));
    }

    public async Task<List<Popular>> Popular(DateTime start,DateTime end)
    {
        await using var c=await db.Open();
        return await c.Read("""
            SELECT TOP(20) i.Name,SUM(i.Quantity),SUM(i.Quantity*i.UnitPrice)
            FROM OrderItems i JOIN Orders o ON o.Id=i.OrderId JOIN Payments p ON p.OrderId=o.Id
            WHERE p.Status='Paid' AND p.UpdatedAt>=@start AND p.UpdatedAt<@end GROUP BY i.Name ORDER BY SUM(i.Quantity) DESC,i.Name
            """,r=>new Popular(r.GetString(0),r.GetInt32(1),r.GetDecimal(2)),null,("start",start),("end",end));
    }

    public async Task<int> NewCustomers(DateTime start,DateTime end)
    {
        await using var c=await db.Open();
        return await c.Scalar<int>("""
            SELECT COUNT(*) FROM Users u JOIN UserRoles ur ON ur.UserId=u.Id JOIN Roles r ON r.Id=ur.RoleId
            WHERE r.Name='Customer' AND u.CreatedAt>=@start AND u.CreatedAt<@end
            """,null,("start",start),("end",end));
    }

    public async Task<List<Activity>> Activity()
    {
        await using var c=await db.Open();
        return await c.Read("""
            SELECT TOP(200) p.Name,a.Action,a.CreatedAt FROM ActivityLogs a JOIN CustomerProfiles p ON p.UserId=a.UserId ORDER BY a.Id DESC
            """,r=>new Activity(r.GetString(0),r.GetString(1),r.GetDateTime(2)));
    }
}
