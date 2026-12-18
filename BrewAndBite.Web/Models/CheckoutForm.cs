namespace BrewAndBite.Web.Models;

public sealed class CheckoutForm
{
    public string? Name { get; set; }
    public string? Phone { get; set; }
    public string? Fulfillment { get; set; }
    public string? Address { get; set; }
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
    public string? Instructions { get; set; }
    public string? Payment { get; set; }
    public Guid RequestId { get; set; }

    public Dictionary<string,string> Errors(bool stripeEnabled,bool invalidCoordinates)
    {
        var errors=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        Check("name",()=>CafeRules.Required(Name,100,"your full name"));
        Check("phone",()=>CafeRules.Phone(Phone,true));
        Check("instructions",()=>CafeRules.Optional(Instructions,500,"Instructions"));
        if(Fulfillment is not ("Takeaway" or "Dine-in" or "Delivery"))
            errors["fulfillment"]="Choose takeaway, dine-in or home delivery.";
        if(Fulfillment=="Delivery")
        {
            Check("address",()=>CafeRules.Required(Address,400,"your delivery address"));
            if(invalidCoordinates || Latitude.HasValue!=Longitude.HasValue || Latitude is < -90 or > 90 || Longitude is < -180 or > 180)
            {
                errors.TryAdd("address","The map pin is invalid. Pick your location again or use the written address.");
                Latitude=Longitude=null;
            }
        }
        if(Payment is not ("Cash" or "Stripe"))
            errors["payment"]="Choose a payment method.";
        else if(Payment=="Stripe" && !stripeEnabled)
            errors["payment"]="Stripe is currently unavailable. Select payment at the café or on delivery.";
        return errors;

        void Check(string field,Func<string> validate)
        {
            try { validate(); }
            catch(CafeException ex){ errors[field]=ex.Message; }
        }
    }

    public CheckoutInput ToInput() => new(Name ?? "",Phone ?? "",Fulfillment ?? "",Address ?? "",Latitude,Longitude,
        Instructions ?? "",Payment ?? "",RequestId);
}

public sealed record CheckoutFeedback(CheckoutForm Form,Dictionary<string,string> Errors)
{
    public const string TempDataKey="CheckoutFeedback";
}
