
namespace LumeraBackend.Models;

public class Order
{
    public int Id { get; set; }
    public Guid? CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Address { get; set; } = "";
    public List<OrderItem> Items { get; set; } = new();
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal ShippingCost { get; set; }
    public string? PromoCode { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; } = "Pending";
    public string PaymentMethod { get; set; } = "";
    public bool StockManaged { get; set; }
    public bool StockReserved { get; set; }
    public string? IdempotencyKey { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public bool HasPriceBreakdown => Subtotal > 0;
}

public class OrderItem
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public decimal Price { get; set; }
    public int Quantity { get; set; }
}

public class CreateOrderRequest
{
    public string CustomerName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Address { get; set; } = "";
    public List<CartLineRequest> Items { get; set; } = new();
    public string? PromoCode { get; set; }
    public string? IdempotencyKey { get; set; }
}

public class CustomerOrderSummary
{
    public int Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; } = "";
    public int ItemCount { get; set; }
}

public class CustomerOrderDetails
{
    public int Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal ShippingCost { get; set; }
    public string? PromoCode { get; set; }
    public decimal Total { get; set; }
    public bool HasPriceBreakdown { get; set; }
    public string Status { get; set; } = "";
    public string PaymentMethod { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Address { get; set; } = "";
    public List<CustomerOrderItem> Items { get; set; } = new();
}

public class CustomerOrderItem
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string Image { get; set; } = "";
    public decimal Price { get; set; }
    public int Quantity { get; set; }
    public decimal LineTotal { get; set; }
}
