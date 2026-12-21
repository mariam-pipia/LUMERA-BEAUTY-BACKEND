namespace LumeraBackend.Models;

public class PromoCode
{
    public const string Percentage = "Percentage";
    public const string Fixed = "Fixed";

    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string DiscountType { get; set; } = Percentage;
    public decimal Value { get; set; }
    public decimal MinimumOrderAmount { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public int? UsageLimit { get; set; }
    public int UsedCount { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class SavePromoCodeRequest
{
    public string Code { get; set; } = "";
    public string DiscountType { get; set; } = PromoCode.Percentage;
    public decimal Value { get; set; }
    public decimal MinimumOrderAmount { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public int? UsageLimit { get; set; }
    public bool IsActive { get; set; } = true;
}

public class CartLineRequest
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public decimal Price { get; set; }
    public int Quantity { get; set; }
}

public class ValidatePromoCodeRequest
{
    public string Code { get; set; } = "";
    public List<CartLineRequest> Items { get; set; } = new();
}
