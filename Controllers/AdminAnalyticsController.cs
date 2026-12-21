using System.Globalization;
using LumeraBackend.Models;
using LumeraBackend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace LumeraBackend.Controllers;

[ApiController]
[Route("api/admin/analytics")]
[Authorize(Roles = "Admin")]
public class AdminAnalyticsController : ControllerBase
{
    private static readonly string[] Ranges = { "today", "7d", "30d", "year" };

    private readonly StoreData storeData;
    private readonly CustomerStore customerStore;
    private readonly StoreSettings settings;

    public AdminAnalyticsController(StoreData storeData, CustomerStore customerStore, IOptions<StoreSettings> settings)
    {
        this.storeData = storeData;
        this.customerStore = customerStore;
        this.settings = settings.Value;
    }

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] string? range)
    {
        string selected = Ranges.Contains(range) ? range! : "30d";
        TimeZoneInfo zone = settings.GetTimeZone();
        DateTime localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        DateTime localToday = localNow.Date;

        DateTime localStart = selected switch
        {
            "today" => localToday,
            "7d" => localToday.AddDays(-6),
            "30d" => localToday.AddDays(-29),
            _ => new DateTime(localToday.Year, 1, 1)
        };

        DateTime startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localStart, DateTimeKind.Unspecified), zone);

        List<Order> allOrders = await storeData.ReadOrdersAsync();
        List<Product> products = await storeData.ReadProductsAsync();
        List<Customer> customers = await customerStore.GetAllAsync();

        List<Order> orders = allOrders.Where(order => order.CreatedAt >= startUtc).ToList();
        List<Order> sales = orders.Where(order => order.Status != "Cancelled").ToList();

        var bestSellers = sales
            .SelectMany(order => order.Items)
            .GroupBy(item => item.ProductId)
            .Select(group => new
            {
                productId = group.Key,
                name = group.Last().ProductName,
                image = products.FirstOrDefault(product => product.Id == group.Key)?.Image ?? "",
                quantity = group.Sum(item => item.Quantity),
                revenue = group.Sum(item => item.Price * item.Quantity)
            })
            .OrderByDescending(item => item.quantity)
            .ThenByDescending(item => item.revenue)
            .Take(5)
            .ToList();

        var lowStock = products
            .Where(product => product.Stock.HasValue && product.Stock.Value <= settings.LowStockThreshold)
            .OrderBy(product => product.Stock)
            .Select(product => new
            {
                id = product.Id,
                name = product.Name,
                image = product.Image,
                stock = product.Stock!.Value
            })
            .ToList();

        Response.Headers.CacheControl = "no-store";

        return Ok(new
        {
            range = selected,
            from = startUtc,
            totals = new
            {
                revenue = sales.Sum(order => order.Total),
                orders = orders.Count,
                averageOrder = sales.Count == 0 ? 0 : Math.Round(sales.Average(order => order.Total), 2),
                customers = customers.Count,
                newCustomers = customers.Count(customer => customer.CreatedAt >= startUtc),
                products = products.Count,
                pending = orders.Count(order => order.Status == "Pending"),
                processing = orders.Count(order => order.Status == "Processing"),
                completed = orders.Count(order => order.Status == "Completed"),
                cancelled = orders.Count(order => order.Status == "Cancelled")
            },
            trend = BuildTrend(selected, sales, zone, localStart, localNow),
            bestSellers,
            recentOrders = allOrders
                .OrderByDescending(order => order.CreatedAt)
                .Take(6)
                .Select(order => new
                {
                    id = order.Id,
                    customerName = order.CustomerName,
                    total = order.Total,
                    status = order.Status,
                    createdAt = order.CreatedAt
                }),
            lowStock,
            lowStockThreshold = settings.LowStockThreshold,
            untrackedProducts = products.Count(product => !product.Stock.HasValue)
        });
    }

    private static List<object> BuildTrend(
        string range,
        List<Order> sales,
        TimeZoneInfo zone,
        DateTime localStart,
        DateTime localNow)
    {
        var culture = CultureInfo.GetCultureInfo("en-GB");
        var buckets = new List<(DateTime Start, string Label)>();
        Func<DateTime, DateTime> bucketOf;

        if (range == "today")
        {
            for (int hour = 0; hour <= localNow.Hour; hour++)
            {
                buckets.Add((localStart.AddHours(hour), $"{hour:00}:00"));
            }

            bucketOf = local => new DateTime(local.Year, local.Month, local.Day, local.Hour, 0, 0);
        }
        else if (range == "year")
        {
            for (int month = 1; month <= localNow.Month; month++)
            {
                var start = new DateTime(localStart.Year, month, 1);
                buckets.Add((start, start.ToString("MMM", culture)));
            }

            bucketOf = local => new DateTime(local.Year, local.Month, 1);
        }
        else
        {
            for (DateTime day = localStart; day <= localNow.Date; day = day.AddDays(1))
            {
                buckets.Add((day, day.ToString("d MMM", culture)));
            }

            bucketOf = local => local.Date;
        }

        Dictionary<DateTime, (decimal Revenue, int Orders)> totals = sales
            .GroupBy(order => bucketOf(TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.SpecifyKind(order.CreatedAt, DateTimeKind.Utc),
                zone
            )))
            .ToDictionary(
                group => group.Key,
                group => (group.Sum(order => order.Total), group.Count())
            );

        return buckets
            .Select(bucket =>
            {
                totals.TryGetValue(bucket.Start, out var value);

                return (object)new
                {
                    label = bucket.Label,
                    revenue = value.Revenue,
                    orders = value.Orders
                };
            })
            .ToList();
    }
}
