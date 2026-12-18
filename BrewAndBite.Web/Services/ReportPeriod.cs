namespace BrewAndBite.Web.Services;

public sealed record ReportPeriod(DateTime Start,DateTime End,string Group)
{
    public static ReportPeriod From(DateTime? start,DateTime? end,string? group)
    {
        var today=DateTime.UtcNow.Date;
        var from=(start ?? today.AddDays(-29)).Date;
        var through=(end ?? today).Date;
        if(from.Year<2000 || through.Year>2099 || through<from || (through-from).TotalDays>3660)
            throw new BrewAndBite.Web.Models.CafeException("Choose a date range of up to ten years between 2000 and 2099.");
        return new(from,through.AddDays(1),group is "week" or "month" or "year" ? group : "day");
    }
}
