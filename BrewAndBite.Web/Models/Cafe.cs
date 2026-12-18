using System.Globalization;
using System.Security.Claims;

namespace BrewAndBite.Web.Models;

public sealed record Product(int Id, int CategoryId, string Category, string Name, string Description, decimal Price, int Stock, bool Available, bool Featured, string Image, byte[] Version)
{
    public bool InStock => Available && Stock > 0;
}
public sealed record Category(int Id, string Name);
public sealed record CafeSettings(string Name, string Address, string Email, string Phone, decimal TaxRate, int LowStock, string Offer);
public sealed record Account(int Id, string Uid, string Email, string Name, string Phone, bool Enabled, string Role);
public sealed record CartLine(Product Product, int Quantity);
public sealed record Coupon(int Id, string Code, string Kind, decimal Value, decimal Minimum, DateTime ExpiresAt, int UsageLimit, bool Active, int Uses);
public sealed record Totals(decimal Subtotal, decimal Tax, decimal Discount, decimal Total);
public sealed record Cart(IReadOnlyList<CartLine> Lines, string CouponCode, Totals Totals, string? CouponError);
public sealed record CheckoutInput(string Name, string Phone, string Fulfillment, string Address, decimal? Latitude, decimal? Longitude, string Instructions, string Payment, Guid RequestId);
public sealed record OrderRow(int Id, int UserId, string Name, string Email, string Phone, string Fulfillment, string Status, decimal Subtotal, decimal Tax, decimal Discount, decimal Total, DateTime CreatedAt, string Method, string PaymentStatus, string Reference, string Address, decimal? Latitude, decimal? Longitude, string Instructions)
{
    public string Number => $"BB-{Id}";
}
public sealed record OrderItem(int ProductId, string Name, decimal Price, int Quantity, int? Rating, string Comment);
public sealed record OrderDetail(OrderRow Order, IReadOnlyList<OrderItem> Items, IReadOnlyList<StatusEntry> Timeline, DateTime InvoicedAt);
public sealed record StatusEntry(string Status, DateTime At);
public sealed record Notice(int Id, int OrderId, string Message, bool Seen, DateTime At);
public sealed record Review(string Customer, string Product, int Stars, string Comment);
public sealed record SalesPoint(DateTime Date, int Orders, int Completed, int Cancelled, int Paid, decimal Revenue);
public sealed record Popular(string Product, int Units, decimal Sales);
public sealed record Dashboard(int Customers, int Products, int Orders, int Pending, int Completed, int Paid, decimal Revenue);
public sealed record Activity(string Name, string Action, DateTime At);
public sealed class CafeException(string message) : Exception(message);

public static class CafeRules
{
    public const string Currency = "USD";
    public static IReadOnlyList<string> OrderStatuses { get; } =
        Array.AsReadOnly(new[]{"Pending","Accepted","Preparing","Ready","Out for Delivery","Delivered","Cancelled"});
    public static string Money(decimal amount) => amount.ToString("C2", CultureInfo.GetCultureInfo("en-US"));
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    public static Totals Price(decimal subtotal, decimal taxRate, Coupon? coupon)
    {
        var discount = coupon is null ? 0 : Round(Math.Min(subtotal, coupon.Kind == "Percent" ? subtotal * coupon.Value / 100 : coupon.Value));
        var tax = Round((subtotal - discount) * taxRate / 100);
        return new(subtotal, tax, discount, subtotal - discount + tax);
    }

    public static string? CouponError(Coupon? coupon, decimal subtotal, DateTime now)
    {
        if (coupon is null || !coupon.Active || coupon.ExpiresAt <= now) return "This coupon is unavailable or expired.";
        if (coupon.Uses >= coupon.UsageLimit) return "This coupon has reached its usage limit.";
        return subtotal < coupon.Minimum ? $"This coupon requires a subtotal of {Money(coupon.Minimum)}." : null;
    }

    public static string[] Next(string status, string fulfillment, string method, string payment) => status switch
    {
        "Pending" when method == "Stripe" && payment != "Paid" => [],
        "Pending" or "Accepted" when payment == "Paid" => [status == "Pending" ? "Accepted" : "Preparing"],
        "Pending" => ["Accepted", "Cancelled"],
        "Accepted" => ["Preparing", "Cancelled"],
        "Preparing" => ["Ready"],
        "Ready" when fulfillment == "Delivery" => ["Out for Delivery"],
        "Ready" or "Out for Delivery" when payment == "Paid" => ["Delivered"],
        _ => []
    };

    public static string? StatusChangeError(OrderRow order,string target,bool isAdmin)
    {
        if(!OrderStatuses.Contains(target)) return "Choose a valid order status.";
        if(target==order.Status) return "This is the current status.";
        if(order.Status is "Delivered" or "Cancelled") return "This order is closed.";
        if(!isAdmin)
            return Next(order.Status,order.Fulfillment,order.Method,order.PaymentStatus).Contains(target)
                ? null : "Choose an available next status.";
        if(order.Method=="Stripe" && order.PaymentStatus!="Paid") return "Waiting for Stripe to confirm payment or cancellation.";
        return target switch
        {
            "Out for Delivery" when order.Fulfillment!="Delivery" => "Only delivery orders can go out for delivery.",
            "Delivered" when order.PaymentStatus!="Paid" => "Record payment before completing the order.",
            "Cancelled" when order.PaymentStatus=="Paid" => "Paid orders require a refund before cancellation.",
            _ => null
        };
    }

    public static int UserId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : throw new CafeException("Sign in to continue.");

    public static string Phone(string? value, bool required)
    {
        var phone=required ? Required(value,30,"your contact number") : Optional(value,30,"Phone");
        if(phone.Length==0) return phone;
        if(!phone.TrimStart('+').All(c=>char.IsAsciiDigit(c) || c is ' ' or '-' or '(' or ')' or '.') ||
            phone.Count(c=>c=='+')>1)
            throw new CafeException("Use digits and ordinary phone separators. A plus sign can only go at the start.");
        var digits=new string(phone.Where(char.IsAsciiDigit).ToArray());
        var international=phone.StartsWith('+');
        var pakistanNumber=international && digits.StartsWith("92",StringComparison.Ordinal) ? digits[2..]
            : !international && digits.StartsWith("0092",StringComparison.Ordinal) ? digits[4..] : null;
        if(!international && digits.StartsWith("03",StringComparison.Ordinal) && digits.Length!=11)
            throw new CafeException("Enter exactly 11 digits for a Pakistani mobile number starting with 03.");
        if(pakistanNumber?.StartsWith("03",StringComparison.Ordinal)==true ||
            (pakistanNumber?.StartsWith('3')==true && pakistanNumber.Length!=10))
            throw new CafeException("After Pakistan’s country code, enter 10 mobile digits starting with 3.");
        if(digits.Length is <7 or >15)
            throw new CafeException("Enter a phone number with 7 to 15 digits.");
        return phone;
    }

    public static string Required(string? value, int max, string label)
    {
        var result = Optional(value, max, label);
        if (result.Length == 0) throw new CafeException($"Enter {label}.");
        return result;
    }

    public static string CouponCode(string? value, bool required)
    {
        var code=required ? Required(value,30,"the coupon code") : Optional(value,30,"Coupon code");
        if(!code.All(c=>char.IsAsciiLetterOrDigit(c) || c=='-'))
            throw new CafeException("Use only letters, numbers and hyphens in the coupon code.");
        return code.ToUpperInvariant();
    }

    public static string Optional(string? value, int max, string label)
    {
        value = value?.Trim() ?? "";
        if (value.Length > max) throw new CafeException($"{label} must be at most {max} characters.");
        return value;
    }
}
