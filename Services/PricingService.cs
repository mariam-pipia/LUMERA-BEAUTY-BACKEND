using LumeraBackend.Models;

namespace LumeraBackend.Services;

public class PriceQuote
{
    public List<OrderItem> Items { get; set; } = new();
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal ShippingCost { get; set; }
    public decimal Total { get; set; }
    public PromoCode? PromoCode { get; set; }
}

public class PricingResult
{
    public PriceQuote? Quote { get; set; }
    public string Error { get; set; } = "";
    public string ErrorField { get; set; } = "";
    public int StatusCode { get; set; } = StatusCodes.Status400BadRequest;

    public bool Succeeded => Quote != null;

    public static PricingResult Fail(string error, string field = "", int statusCode = StatusCodes.Status400BadRequest)
    {
        return new PricingResult { Error = error, ErrorField = field, StatusCode = statusCode };
    }
}

public static class PricingService
{
    public const int MaximumQuantity = 99;
    public const int MaximumLines = 50;

    public static string NormalizeCode(string? code)
    {
        return (code ?? "").Trim().ToUpperInvariant();
    }

    public static PricingResult Calculate(
        IEnumerable<CartLineRequest> lines,
        List<Product> products,
        List<PromoCode> promoCodes,
        string? promoCode,
        StoreSettings settings,
        DateTime nowUtc)
    {
        List<CartLineRequest> requested = (lines ?? Enumerable.Empty<CartLineRequest>()).ToList();

        if (requested.Count == 0)
        {
            return PricingResult.Fail("Your bag is empty.", "items");
        }

        if (requested.Count > MaximumLines ||
            requested.Any(line => line.Quantity <= 0 || line.Quantity > MaximumQuantity))
        {
            return PricingResult.Fail("Invalid product information.", "items");
        }

        Dictionary<int, Product> catalog = products
            .GroupBy(product => product.Id)
            .ToDictionary(group => group.Key, group => group.First());

        CartLineRequest? missing = requested.FirstOrDefault(line => !catalog.ContainsKey(line.ProductId));

        if (missing != null)
        {
            string name = string.IsNullOrWhiteSpace(missing.ProductName) ? "A product" : $"\"{missing.ProductName.Trim()}\"";
            return PricingResult.Fail($"{name} is no longer available. Please remove it from your bag.", "items");
        }

        var items = new List<OrderItem>();

        foreach (IGrouping<int, CartLineRequest> group in requested.GroupBy(line => line.ProductId))
        {
            Product product = catalog[group.Key];
            int quantity = group.Sum(line => line.Quantity);

            if (quantity > MaximumQuantity)
            {
                return PricingResult.Fail("Invalid product information.", "items");
            }

            if (product.Stock.HasValue && product.Stock.Value < quantity)
            {
                string message = product.Stock.Value <= 0
                    ? $"\"{product.Name}\" is out of stock. Please remove it from your bag."
                    : $"Only {product.Stock.Value} of \"{product.Name}\" left. Please lower the quantity in your bag.";

                return PricingResult.Fail(message, "items", StatusCodes.Status409Conflict);
            }

            items.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                Price = product.Price,
                Quantity = quantity
            });
        }

        decimal subtotal = items.Sum(item => item.Price * item.Quantity);
        decimal discount = 0;
        PromoCode? appliedCode = null;
        string code = NormalizeCode(promoCode);

        if (code != "")
        {
            PromoCode? promo = promoCodes.FirstOrDefault(item => item.Code == code);
            string? error = GetPromoError(promo, subtotal, nowUtc);

            if (error != null)
            {
                return PricingResult.Fail(error, "promoCode");
            }

            appliedCode = promo;
            discount = GetDiscount(promo!, subtotal);
        }

        decimal shipping = settings.GetShipping(subtotal - discount);

        return new PricingResult
        {
            Quote = new PriceQuote
            {
                Items = items,
                Subtotal = subtotal,
                Discount = discount,
                ShippingCost = shipping,
                Total = subtotal - discount + shipping,
                PromoCode = appliedCode
            }
        };
    }

    public static string? GetPromoError(PromoCode? promo, decimal subtotal, DateTime nowUtc)
    {
        if (promo == null || !promo.IsActive)
        {
            return "This promo code is not valid.";
        }

        if (promo.ExpiresAt.HasValue && promo.ExpiresAt.Value <= nowUtc)
        {
            return "This promo code has expired.";
        }

        if (promo.UsageLimit.HasValue && promo.UsedCount >= promo.UsageLimit.Value)
        {
            return "This promo code has reached its usage limit.";
        }

        if (subtotal < promo.MinimumOrderAmount)
        {
            return $"This promo code requires a minimum order of {EmailTemplates.Money(promo.MinimumOrderAmount)}.";
        }

        return null;
    }

    public static decimal GetDiscount(PromoCode promo, decimal subtotal)
    {
        decimal discount = promo.DiscountType == PromoCode.Percentage
            ? Math.Round(subtotal * promo.Value / 100m, 2, MidpointRounding.AwayFromZero)
            : promo.Value;

        return Math.Min(Math.Max(discount, 0), subtotal);
    }

    public static string Describe(PromoCode promo)
    {
        return promo.DiscountType == PromoCode.Percentage
            ? $"{promo.Value:0.##}% off"
            : $"{EmailTemplates.Money(promo.Value)} off";
    }
}
