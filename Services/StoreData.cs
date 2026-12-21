using System.Text.Json;
using LumeraBackend.Models;

namespace LumeraBackend.Services;

public class StoreData
{
    private readonly SemaphoreSlim writeLock = new(1, 1);
    private readonly string productsPath;
    private readonly string ordersPath;
    private readonly string promoCodesPath;

    private readonly JsonSerializerOptions productOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly JsonSerializerOptions orderOptions = new()
    {
        WriteIndented = true
    };

    public StoreData(IWebHostEnvironment environment)
    {
        string folder = Path.Combine(environment.ContentRootPath, "Data");

        Directory.CreateDirectory(folder);

        productsPath = Path.Combine(folder, "products.json");
        ordersPath = Path.Combine(folder, "orders.json");
        promoCodesPath = Path.Combine(folder, "promo-codes.json");

        foreach (string path in new[] { productsPath, ordersPath, promoCodesPath })
        {
            if (!File.Exists(path))
            {
                File.WriteAllText(path, "[]");
            }
        }
    }

    public Task<List<Product>> ReadProductsAsync()
    {
        return ReadAsync<Product>(productsPath, productOptions);
    }

    public Task SaveProductsAsync(List<Product> products)
    {
        return SaveAsync(productsPath, products, productOptions);
    }

    public Task<List<Order>> ReadOrdersAsync()
    {
        return ReadAsync<Order>(ordersPath, orderOptions);
    }

    public Task SaveOrdersAsync(List<Order> orders)
    {
        return SaveAsync(ordersPath, orders, orderOptions);
    }

    public Task<List<PromoCode>> ReadPromoCodesAsync()
    {
        return ReadAsync<PromoCode>(promoCodesPath, productOptions);
    }

    public Task SavePromoCodesAsync(List<PromoCode> promoCodes)
    {
        return SaveAsync(promoCodesPath, promoCodes, productOptions);
    }

    public async Task<T> WriteAsync<T>(Func<Task<T>> action)
    {
        await writeLock.WaitAsync();

        try
        {
            return await action();
        }
        finally
        {
            writeLock.Release();
        }
    }

    private static async Task<List<T>> ReadAsync<T>(string path, JsonSerializerOptions options)
    {
        if (!File.Exists(path))
        {
            return new List<T>();
        }

        string json = await File.ReadAllTextAsync(path);

        if (string.IsNullOrWhiteSpace(json))
        {
            return new List<T>();
        }

        return JsonSerializer.Deserialize<List<T>>(json, options) ?? new List<T>();
    }

    private static async Task SaveAsync<T>(string path, List<T> items, JsonSerializerOptions options)
    {
        string json = JsonSerializer.Serialize(items, options);
        string temporaryPath = path + ".tmp";

        await File.WriteAllTextAsync(temporaryPath, json);
        File.Move(temporaryPath, path, true);
    }
}
