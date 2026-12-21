
using LumeraBackend.Models;
using LumeraBackend.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace LumeraBackend.Controllers;

[ApiController]
[Route("api/[controller]")]
public class OrdersController : ControllerBase
{
    public const string PaymentOnDelivery = "Pay on delivery";

    private static readonly string[] AllowedStatuses =
    {
        "Pending",
        "Processing",
        "Completed",
        "Cancelled"
    };

    private readonly StoreData storeData;
    private readonly EmailQueue emailQueue;
    private readonly StoreSettings settings;

    public OrdersController(
        StoreData storeData,
        EmailQueue emailQueue,
        IOptions<StoreSettings> settings)
    {
        this.storeData = storeData;
        this.emailQueue = emailQueue;
        this.settings = settings.Value;
    }

    [HttpPost]
    [AllowAnonymous]
    public async Task<IActionResult> CreateOrder(CreateOrderRequest request)
    {
        Customer? customer = await CustomerAuthentication.GetSignedInCustomerAsync(HttpContext);

        string customerName = CustomerValidator.CleanName(request.CustomerName);
        string email = customer?.Email ?? CustomerValidator.CleanEmail(request.Email);
        string address = (request.Address ?? "").Trim();
        string? idempotencyKey = CleanIdempotencyKey(request.IdempotencyKey);

        if (customerName == "" && customer != null)
        {
            customerName = customer.FullName;
        }

        if (customerName == "" || email == "" || address == "" ||
            request.Items == null || request.Items.Count == 0)
        {
            return BadRequest(new
            {
                message = "Please fill in all required fields."
            });
        }

        if (CustomerValidator.ValidateName(customerName) is string nameError)
        {
            return BadRequest(new { message = nameError });
        }

        if (CustomerValidator.ValidateEmail(email) is string emailError)
        {
            return BadRequest(new { message = emailError });
        }

        if (address.Length < 5 || address.Length > 300)
        {
            return BadRequest(new { message = "Please enter a full delivery address." });
        }

        var outcome = await storeData.WriteAsync(async () =>
        {
            List<Order> orders = await storeData.ReadOrdersAsync();

            if (idempotencyKey != null)
            {
                Order? existing = orders.FirstOrDefault(order =>
                    order.IdempotencyKey == idempotencyKey &&
                    string.Equals(order.Email, email, StringComparison.OrdinalIgnoreCase) &&
                    order.CreatedAt > DateTime.UtcNow.AddDays(-1)
                );

                if (existing != null)
                {
                    return (Order: existing, Error: (PricingResult?)null, IsNew: false);
                }
            }

            List<Product> products = await storeData.ReadProductsAsync();
            List<PromoCode> promoCodes = await storeData.ReadPromoCodesAsync();

            PricingResult pricing = PricingService.Calculate(
                request.Items,
                products,
                promoCodes,
                request.PromoCode,
                settings,
                DateTime.UtcNow
            );

            if (!pricing.Succeeded)
            {
                return (Order: (Order?)null, Error: pricing, IsNew: false);
            }

            PriceQuote quote = pricing.Quote!;

            var order = new Order
            {
                Id = orders.Count == 0 ? 1 : orders.Max(o => o.Id) + 1,
                CustomerId = customer?.Id,
                CustomerName = customerName,
                Email = email,
                Address = address,
                Items = quote.Items,
                Subtotal = quote.Subtotal,
                Discount = quote.Discount,
                ShippingCost = quote.ShippingCost,
                PromoCode = quote.PromoCode?.Code,
                Total = quote.Total,
                Status = "Pending",
                PaymentMethod = PaymentOnDelivery,
                StockManaged = true,
                StockReserved = true,
                IdempotencyKey = idempotencyKey,
                CreatedAt = DateTime.UtcNow
            };

            AdjustStock(products, order.Items, -1);
            await storeData.SaveProductsAsync(products);

            if (quote.PromoCode != null)
            {
                quote.PromoCode.UsedCount++;
                await storeData.SavePromoCodesAsync(promoCodes);
            }

            orders.Add(order);
            await storeData.SaveOrdersAsync(orders);

            return (Order: (Order?)order, Error: (PricingResult?)null, IsNew: true);
        });

        if (outcome.Error != null)
        {
            return StatusCode(outcome.Error.StatusCode, new
            {
                message = outcome.Error.Error,
                field = outcome.Error.ErrorField
            });
        }

        Order created = outcome.Order!;

        if (outcome.IsNew)
        {
            emailQueue.Enqueue(EmailTemplates.OrderConfirmation(
                created,
                settings.ResolveFrontendUrl(Request),
                settings.GetTimeZone()
            ));
        }

        return Ok(new
        {
            message = "Order placed successfully!",
            orderId = created.Id,
            subtotal = created.Subtotal,
            discount = created.Discount,
            shippingCost = created.ShippingCost,
            promoCode = created.PromoCode,
            total = created.Total,
            paymentMethod = created.PaymentMethod
        });
    }

    [HttpGet("mine")]
    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme, Roles = CustomerAuthentication.Role)]
    public async Task<IActionResult> GetMyOrders()
    {
        Guid? customerId = CustomerAuthentication.GetCustomerId(User);

        if (customerId == null)
        {
            return Unauthorized(new { message = "Please log in again." });
        }

        List<CustomerOrderSummary> orders = (await storeData.ReadOrdersAsync())
            .Where(order => order.CustomerId == customerId)
            .OrderByDescending(order => order.CreatedAt)
            .Select(order => new CustomerOrderSummary
            {
                Id = order.Id,
                CreatedAt = order.CreatedAt,
                Total = order.Total,
                Status = order.Status,
                ItemCount = order.Items.Sum(item => item.Quantity)
            })
            .ToList();

        Response.Headers.CacheControl = "no-store";

        return Ok(orders);
    }

    [HttpGet("mine/{id:int}")]
    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme, Roles = CustomerAuthentication.Role)]
    public async Task<IActionResult> GetMyOrderById(int id)
    {
        Guid? customerId = CustomerAuthentication.GetCustomerId(User);

        if (customerId == null)
        {
            return Unauthorized(new { message = "Please log in again." });
        }

        Order? order = (await storeData.ReadOrdersAsync()).FirstOrDefault(
            o => o.Id == id && o.CustomerId == customerId
        );

        if (order == null)
        {
            return NotFound(new
            {
                message = "Order not found."
            });
        }

        Dictionary<int, string> images = (await storeData.ReadProductsAsync())
            .GroupBy(product => product.Id)
            .ToDictionary(group => group.Key, group => group.First().Image);

        Response.Headers.CacheControl = "no-store";

        return Ok(new CustomerOrderDetails
        {
            Id = order.Id,
            CreatedAt = order.CreatedAt,
            Subtotal = order.Subtotal,
            Discount = order.Discount,
            ShippingCost = order.ShippingCost,
            PromoCode = order.PromoCode,
            Total = order.Total,
            HasPriceBreakdown = order.HasPriceBreakdown,
            Status = order.Status,
            PaymentMethod = order.PaymentMethod,
            CustomerName = order.CustomerName,
            Email = order.Email,
            Address = order.Address,
            Items = order.Items.Select(item => new CustomerOrderItem
            {
                ProductId = item.ProductId,
                ProductName = item.ProductName,
                Image = images.GetValueOrDefault(item.ProductId, ""),
                Price = item.Price,
                Quantity = item.Quantity,
                LineTotal = item.Price * item.Quantity
            }).ToList()
        });
    }

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetOrders()
    {
        List<Order> orders = await storeData.ReadOrdersAsync();

        return Ok(orders);
    }

    [HttpGet("{id}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetOrderById(int id)
    {
        List<Order> orders = await storeData.ReadOrdersAsync();

        Order? order = orders.FirstOrDefault(o => o.Id == id);

        if (order == null)
        {
            return NotFound(new
            {
                message = "Order not found."
            });
        }

        return Ok(order);
    }

    [HttpPut("{id}/status")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateOrderStatus(
        int id,
        UpdateOrderStatusRequest request)
    {
        string? status = AllowedStatuses.FirstOrDefault(
            s => s.Equals(
                request.Status?.Trim(),
                StringComparison.OrdinalIgnoreCase
            )
        );

        if (status == null)
        {
            return BadRequest(new
            {
                message = "Invalid order status."
            });
        }

        var outcome = await storeData.WriteAsync(async () =>
        {
            List<Order> orders = await storeData.ReadOrdersAsync();

            Order? order = orders.FirstOrDefault(o => o.Id == id);

            if (order == null)
            {
                return (Order: (Order?)null, Changed: false, Error: "Order not found.", Code: StatusCodes.Status404NotFound);
            }

            if (order.Status == status)
            {
                return (Order: (Order?)order, Changed: false, Error: "", Code: StatusCodes.Status200OK);
            }

            bool cancelling = status == "Cancelled";
            bool reopening = order.Status == "Cancelled";
            List<Product>? products = null;
            List<PromoCode>? promoCodes = null;

            if (cancelling && order.StockReserved)
            {
                products = await storeData.ReadProductsAsync();
                AdjustStock(products, order.Items, 1);
                order.StockReserved = false;
            }

            if (reopening && order.StockManaged && !order.StockReserved)
            {
                products = await storeData.ReadProductsAsync();
                string? shortage = FindShortage(products, order.Items);

                if (shortage != null)
                {
                    return (Order: (Order?)null, Changed: false, Error: shortage, Code: StatusCodes.Status409Conflict);
                }

                AdjustStock(products, order.Items, -1);
                order.StockReserved = true;
            }

            if (!string.IsNullOrWhiteSpace(order.PromoCode) && (cancelling || reopening))
            {
                promoCodes = await storeData.ReadPromoCodesAsync();
                PromoCode? promo = promoCodes.FirstOrDefault(item => item.Code == order.PromoCode);

                if (promo != null)
                {
                    promo.UsedCount = Math.Max(0, promo.UsedCount + (cancelling ? -1 : 1));
                }
            }

            order.Status = status;
            order.UpdatedAt = DateTime.UtcNow;

            if (products != null)
            {
                await storeData.SaveProductsAsync(products);
            }

            if (promoCodes != null)
            {
                await storeData.SavePromoCodesAsync(promoCodes);
            }

            await storeData.SaveOrdersAsync(orders);

            return (Order: (Order?)order, Changed: true, Error: "", Code: StatusCodes.Status200OK);
        });

        if (outcome.Order == null)
        {
            return StatusCode(outcome.Code, new { message = outcome.Error });
        }

        if (outcome.Changed)
        {
            EmailMessage? email = EmailTemplates.OrderStatusChanged(
                outcome.Order,
                settings.ResolveFrontendUrl(Request)
            );

            if (email != null)
            {
                emailQueue.Enqueue(email);
            }
        }

        return Ok(new
        {
            message = "Order status updated successfully.",
            orderId = outcome.Order.Id,
            status = outcome.Order.Status
        });
    }

    private static void AdjustStock(List<Product> products, IEnumerable<OrderItem> items, int direction)
    {
        foreach (OrderItem item in items)
        {
            Product? product = products.FirstOrDefault(p => p.Id == item.ProductId);

            if (product?.Stock == null)
            {
                continue;
            }

            product.Stock = Math.Max(0, product.Stock.Value + direction * item.Quantity);
        }
    }

    private static string? FindShortage(List<Product> products, IEnumerable<OrderItem> items)
    {
        foreach (OrderItem item in items)
        {
            Product? product = products.FirstOrDefault(p => p.Id == item.ProductId);

            if (product?.Stock != null && product.Stock.Value < item.Quantity)
            {
                return $"Not enough stock to reopen this order: only {product.Stock.Value} of \"{product.Name}\" left.";
            }
        }

        return null;
    }

    private static string? CleanIdempotencyKey(string? key)
    {
        string value = (key ?? "").Trim();

        return value.Length is >= 8 and <= 100 && value.All(c => char.IsLetterOrDigit(c) || c == '-')
            ? value
            : null;
    }
}

public class UpdateOrderStatusRequest
{
    public string Status { get; set; } = "";
}
