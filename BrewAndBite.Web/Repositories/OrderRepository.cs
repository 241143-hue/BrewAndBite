using BrewAndBite.Web.Models;
using Microsoft.Data.SqlClient;

namespace BrewAndBite.Web.Repositories;

public sealed class OrderRepository(SqlStore db)
{
    private const string OrderSelect = """
        SELECT o.Id,o.UserId,o.CustomerName,o.Email,o.Phone,o.Fulfillment,o.Status,o.Subtotal,o.Tax,o.Discount,o.Total,o.CreatedAt,
        p.Method,p.Status,COALESCE(p.IntentId,p.SessionId,''),COALESCE(a.Address,''),a.Latitude,a.Longitude,o.Instructions
        FROM Orders o JOIN Payments p ON p.OrderId=o.Id LEFT JOIN DeliveryAddresses a ON a.Id=o.AddressId
        """;
    private static OrderRow Map(SqlDataReader r) => new(r.GetInt32(0),r.GetInt32(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),
        r.GetString(6),r.GetDecimal(7),r.GetDecimal(8),r.GetDecimal(9),r.GetDecimal(10),r.GetDateTime(11),r.GetString(12),r.GetString(13),
        r.GetString(14),r.GetString(15),r.IsDBNull(16)?null:r.GetDecimal(16),r.IsDBNull(17)?null:r.GetDecimal(17),r.GetString(18));

    public async Task<List<OrderRow>> List(int? user, string search="", string status="", string payment="",int take=int.MaxValue,bool recentPayment=false)
    {
        await using var c=await db.Open();
        return await c.Read(OrderSelect.Replace("SELECT o.Id","SELECT TOP (@take) o.Id")+"""
             WHERE (@user IS NULL OR o.UserId=@user) AND (@status='' OR o.Status=@status) AND (@payment='' OR p.Status=@payment)
             AND (@search='' OR CHARINDEX(@search,o.CustomerName)>0 OR CHARINDEX(@search,o.Email)>0
             OR CONCAT('BB-',o.Id)=@search OR CONVERT(varchar(12),o.Id)=@search OR p.SessionId=@search OR p.IntentId=@search)
             ORDER BY CASE WHEN @recent=1 THEN p.UpdatedAt ELSE o.CreatedAt END DESC,o.Id DESC
            """,Map,null,("user",user),("search",search),("status",status),("payment",payment),("take",take),("recent",recentPayment));
    }

    private static async Task<OrderRow?> ReadOrder(SqlConnection c, SqlTransaction? t, int id, int? user) =>
        (await c.Read(OrderSelect+" WHERE o.Id=@id AND (@user IS NULL OR o.UserId=@user)",Map,t,("id",id),("user",user))).SingleOrDefault();

    public async Task<OrderDetail?> Detail(int id, int? user)
    {
        await using var c=await db.Open();
        var order=await ReadOrder(c,null,id,user);
        if(order is null) return null;
        var items=await c.Read("""
            SELECT i.ProductId,i.Name,i.UnitPrice,i.Quantity,r.Stars,COALESCE(r.Comment,'') FROM OrderItems i
            LEFT JOIN Reviews r ON r.OrderId=i.OrderId AND r.ProductId=i.ProductId WHERE i.OrderId=@id ORDER BY i.ProductId
            """,r=>new OrderItem(r.GetInt32(0),r.GetString(1),r.GetDecimal(2),r.GetInt32(3),r.IsDBNull(4)?null:r.GetInt32(4),r.GetString(5)),null,("id",id));
        var timeline=await c.Read("SELECT Status,ChangedAt FROM OrderStatusHistory WHERE OrderId=@id ORDER BY Id",
            r=> new StatusEntry(r.GetString(0),r.GetDateTime(1)),null,("id",id));
        var issued=await c.Scalar<DateTime>("SELECT IssuedAt FROM Invoices WHERE OrderId=@id",null,("id",id));
        return new(order,items,timeline,issued);
    }

    public Task<int> Create(Account user,CheckoutInput input) => db.Transaction(async(c,t)=>
    {
        var name=CafeRules.Required(input.Name,100,"your name");
        var phone=CafeRules.Phone(input.Phone,true);
        var instructions=CafeRules.Optional(input.Instructions,500,"Instructions");
        if(input.RequestId==Guid.Empty || input.Fulfillment is not ("Dine-in" or "Takeaway" or "Delivery") || input.Payment is not ("Cash" or "Stripe"))
            throw new CafeException("Choose a fulfillment and payment method.");
        var cartId=await CartRepository.LockCart(c,t,user.Id);
        var existing=await c.Scalar<int>("SELECT Id FROM Orders WHERE UserId=@u AND RequestId=@request",t,("u",user.Id),("request",input.RequestId));
        if(existing>0) return existing;
        var cart=await CartRepository.ReadCart(c,t,cartId,reserve:true);
        if(cart.Lines.Count==0) throw new CafeException("Your cart is empty.");
        if(cart.CouponError is { } error) throw new CafeException(error);
        if(input.Payment=="Stripe" && (cart.Totals.Total < 0.50m || cart.Totals.Total > 999999.99m))
            throw new CafeException("Choose payment at the café or on delivery for this total.");
        int? addressId=null;
        if(input.Fulfillment=="Delivery")
        {
            var address=CafeRules.Required(input.Address,400,"your delivery address");
            if(input.Latitude.HasValue!=input.Longitude.HasValue || input.Latitude is < -90 or > 90 || input.Longitude is < -180 or > 180)
                throw new CafeException("Confirm a valid delivery location.");
            addressId=await c.Scalar<int>("INSERT DeliveryAddresses(UserId,Address,Latitude,Longitude) OUTPUT inserted.Id VALUES(@u,@address,@lat,@lng)",
                t,("u",user.Id),("address",address),("lat",input.Latitude),("lng",input.Longitude));
        }
        var total=cart.Totals;
        var id=await c.Scalar<int>("""
            INSERT Orders(UserId,RequestId,CustomerName,Email,Phone,Fulfillment,AddressId,Instructions,Subtotal,Tax,Discount,Total)
            OUTPUT inserted.Id VALUES(@u,@request,@name,@email,@phone,@fulfillment,@address,@instructions,@subtotal,@tax,@discount,@total)
            """,t,("u",user.Id),("request",input.RequestId),("name",name),("email",user.Email),("phone",phone),("fulfillment",input.Fulfillment),
            ("address",addressId),("instructions",instructions),("subtotal",total.Subtotal),("tax",total.Tax),("discount",total.Discount),("total",total.Total));
        foreach(var line in cart.Lines)
        {
            var product=line.Product;
            var updated=await c.Execute("UPDATE Products SET Stock=Stock-@q WHERE Id=@p AND Available=1 AND Archived=0 AND Stock>=@q",
                t,("p",product.Id),("q",line.Quantity));
            if(updated!=1) throw new CafeException($"Check the available quantity of {product.Name}.");
            await c.Execute("INSERT OrderItems VALUES(@id,@p,@name,@price,@q)",
                t,("id",id),("p",product.Id),("name",product.Name),("price",product.Price),("q",line.Quantity));
        }
        if(cart.CouponCode.Length>0) await c.Execute("""
            INSERT CouponUsage(OrderId,CouponId) SELECT @id,Id FROM Coupons WHERE Code=@code;
            """,t,("id",id),("code",cart.CouponCode));
        await c.Execute("""
            INSERT Payments(OrderId,Method,Amount) VALUES(@id,@method,@total);
            INSERT Invoices(OrderId) VALUES(@id);
            DELETE CartItems WHERE CartId=@cart;
            UPDATE Carts SET CouponCode=NULL WHERE Id=@cart;
            """,t,("id",id),("method",input.Payment),("total",total.Total),("cart",cartId));
        await RecordStatus(c,t,id,user.Id,"Pending");
        return id;
    });

    public Task ChangeStatus(int actor,int id,string status,bool cashPaid=false,bool isAdmin=false,string? expectedStatus=null) => db.Transaction(async(c,t)=>
    {
        await Lock(c,t,id);
        var order=await ReadOrder(c,t,id,null) ?? throw new CafeException("Order not found.");
        if(cashPaid)
        {
            if(order.Method!="Cash" || order.PaymentStatus!="Pending" || order.Status is not ("Ready" or "Out for Delivery"))
                throw new CafeException("Cash can be recorded when the order is ready for handoff.");
            await c.Execute("UPDATE Payments SET Status='Paid',UpdatedAt=SYSUTCDATETIME() WHERE OrderId=@id",t,("id",id));
            await Notify(c,t,order,"Cash payment recorded.");
        }
        else
        {
            if(expectedStatus is not null && expectedStatus!=order.Status)
                throw new CafeException("The order status changed. Choose an update from the current status.");
            if(CafeRules.StatusChangeError(order,status,isAdmin) is { } error) throw new CafeException(error);
            if(status=="Cancelled") await Release(c,t,order,"Cancelled");
            else await RecordStatus(c,t,id,order.UserId,status);
        }
        await c.Audit(t,actor,$"Order {id}: {(cashPaid?"cash payment recorded":status)}");
        return id;
    });

    internal static Task<int> Lock(SqlConnection c,SqlTransaction t,int id) =>
        c.Scalar<int>("SELECT Id FROM Orders WITH(UPDLOCK,HOLDLOCK) WHERE Id=@id",t,("id",id));

    private static Task<int> RecordStatus(SqlConnection c,SqlTransaction t,int id,int user,string status) => c.Execute("""
        UPDATE Orders SET Status=@status WHERE Id=@id;
        INSERT OrderStatusHistory(OrderId,Status) VALUES(@id,@status);
        INSERT Notifications(UserId,OrderId,Message) VALUES(@u,@id,CONCAT('Order BB-',@id,': ',@status));
        """,t,("id",id),("u",user),("status",status));

    private static Task<int> Notify(SqlConnection c,SqlTransaction t,OrderRow order,string message) =>
        c.Execute("INSERT Notifications(UserId,OrderId,Message) VALUES(@u,@id,@message)",t,("u",order.UserId),("id",order.Id),("message",message));

    internal static async Task Release(SqlConnection c,SqlTransaction t,OrderRow order,string paymentStatus)
    {
        await c.Execute("""
            UPDATE p SET Stock=p.Stock+i.Quantity FROM Products p JOIN OrderItems i ON i.ProductId=p.Id WHERE i.OrderId=@id;
            DELETE CouponUsage WHERE OrderId=@id;
            UPDATE Payments SET Status=@status,UpdatedAt=SYSUTCDATETIME() WHERE OrderId=@id;
            """,t,("id",order.Id),("status",paymentStatus));
        await RecordStatus(c,t,order.Id,order.UserId,"Cancelled");
    }

    public async Task<List<Notice>> Notices(int user)
    {
        await using var c=await db.Open();
        return await c.Read("SELECT TOP(100) Id,OrderId,Message,IsRead,CreatedAt FROM Notifications WHERE UserId=@u ORDER BY Id DESC",
            r=>new Notice(r.GetInt32(0),r.GetInt32(1),r.GetString(2),r.GetBoolean(3),r.GetDateTime(4)),null,("u",user));
    }

    public async Task MarkRead(int user)
    {
        await using var c=await db.Open();
        await c.Execute("UPDATE Notifications SET IsRead=1 WHERE UserId=@u AND IsRead=0",null,("u",user));
    }

    public Task Review(int user,int order,int product,int stars,string comment) => db.Transaction(async(c,t)=>
    {
        if(stars is <1 or >5) throw new CafeException("Choose 1 to 5 stars.");
        comment=CafeRules.Optional(comment,500,"Review");
        var authorized=await c.Scalar<int>("""
            SELECT COUNT(*) FROM Orders o JOIN OrderItems i ON i.OrderId=o.Id
            WHERE o.Id=@id AND o.UserId=@u AND i.ProductId=@p AND o.Status='Delivered'
            """,t,("id",order),("u",user),("p",product));
        if(authorized==0) throw new CafeException("Reviews are available for completed orders.");
        await c.Scalar<int>("SELECT Id FROM Reviews WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@id AND ProductId=@p",t,("id",order),("p",product));
        return await c.Execute("""
            UPDATE Reviews SET Stars=@stars,Comment=@comment WHERE OrderId=@id AND ProductId=@p;
            IF @@ROWCOUNT=0 INSERT Reviews(OrderId,ProductId,Stars,Comment) VALUES(@id,@p,@stars,@comment);
            """,t,("id",order),("p",product),("stars",stars),("comment",comment));
    });

    public async Task<Guid> RequestId(int orderId)
    {
        await using var c=await db.Open();
        return await c.Scalar<Guid>("SELECT RequestId FROM Orders WHERE Id=@id",null,("id",orderId));
    }

    public async Task<string?> Session(int id)
    {
        await using var c=await db.Open();
        return await c.Scalar<string>("SELECT SessionId FROM Payments WHERE OrderId=@id",null,("id",id));
    }

    public Task StoreSession(int id,string session) => db.Transaction(async(c,t)=>
    {
        await Lock(c,t,id);
        var changed=await c.Execute("""
            UPDATE Payments SET SessionId=COALESCE(SessionId,@session)
            WHERE OrderId=@id AND Method='Stripe' AND (SessionId IS NULL OR SessionId=@session)
            """,t,("id",id),("session",session));
        if(changed!=1) throw new CafeException("The payment session could not be attached to the order.");
        return changed;
    });

    public Task ApplyStripeOutcome(string? eventId,int id,string session,string? intent,decimal amount,Guid requestId,string outcome) => db.Transaction(async(c,t)=>
    {
        if(eventId is not null && await c.Scalar<int>("SELECT COUNT(*) FROM StripeEvents WITH(UPDLOCK,HOLDLOCK) WHERE Id=@event",t,("event",eventId))>0) return false;
        await Lock(c,t,id);
        var order=await ReadOrder(c,t,id,null);
        var correlation=await c.Scalar<Guid>("SELECT RequestId FROM Orders WHERE Id=@id",t,("id",id));
        if(correlation!=requestId) return false;
        var stored=await c.Scalar<string>("SELECT SessionId FROM Payments WHERE OrderId=@id",t,("id",id));
        if(order is null || order.Method!="Stripe" || order.Total!=amount ||
            (stored!=session && (stored is not null || eventId is null))) return false;
        if(order.PaymentStatus=="Pending" && order.Status=="Pending")
        {
            if(outcome=="Paid")
            {
                await c.Execute("""
                    UPDATE Payments SET SessionId=@session,IntentId=@intent,Status='Paid',UpdatedAt=SYSUTCDATETIME() WHERE OrderId=@id;
                    """,t,("id",id),("session",session),("intent",intent));
                await Notify(c,t,order,"Online payment confirmed.");
            }
            else
            {
                await c.Execute("UPDATE Payments SET SessionId=@session WHERE OrderId=@id",t,("id",id),("session",session));
                await Release(c,t,order,outcome);
            }
        }
        if(eventId is not null) await c.Execute("INSERT StripeEvents(Id) VALUES(@event)",t,("event",eventId));
        return true;
    });
}
