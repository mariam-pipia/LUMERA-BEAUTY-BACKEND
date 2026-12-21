namespace LumeraBackend.Services;

public class StoreSettings
{
    public const string SectionName = "Store";

    public string SupportEmail { get; set; } = "";
    public string BusinessHours { get; set; } = "";
    public string Instagram { get; set; } = "";
    public string Facebook { get; set; } = "";
    public string TikTok { get; set; } = "";
    public string Pinterest { get; set; } = "";
    public decimal ShippingCost { get; set; } = 10;
    public decimal FreeShippingFrom { get; set; } = 150;
    public int LowStockThreshold { get; set; } = 5;
    public string TimeZone { get; set; } = "Asia/Tbilisi";
    public string FrontendBaseUrl { get; set; } = "http://127.0.0.1:5501";

    public string[] AllowedOrigins { get; set; } =
    {
        "http://127.0.0.1:5500",
        "http://localhost:5500",
        "http://127.0.0.1:5501",
        "http://localhost:5501"
    };

    public decimal GetShipping(decimal subtotal)
    {
        if (subtotal <= 0)
        {
            return 0;
        }

        return subtotal >= FreeShippingFrom ? 0 : ShippingCost;
    }

    public TimeZoneInfo GetTimeZone()
    {
        foreach (string id in new[] { TimeZone, "Asia/Tbilisi", "Georgian Standard Time" })
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone("Store", TimeSpan.FromHours(4), "Store", "Store");
    }

    public string ResolveFrontendUrl(HttpRequest request)
    {
        string origin = request.Headers.Origin.ToString().TrimEnd('/');

        if (AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
        {
            return origin;
        }

        return FrontendBaseUrl.TrimEnd('/');
    }
}
