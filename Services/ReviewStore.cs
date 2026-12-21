using System.Text.Json;
using LumeraBackend.Models;

namespace LumeraBackend.Services;

public class ReviewStore
{
    private readonly string filePath;
    private readonly SemaphoreSlim fileLock = new(1, 1);

    private readonly JsonSerializerOptions options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public ReviewStore(IWebHostEnvironment environment)
    {
        string folder = Path.Combine(environment.ContentRootPath, "Data");

        Directory.CreateDirectory(folder);

        filePath = Path.Combine(folder, "reviews.json");

        if (!File.Exists(filePath))
        {
            File.WriteAllText(filePath, "[]");
        }
    }

    public async Task<List<Review>> GetForProductAsync(int productId)
    {
        return (await ReadAsync()).Where(review => review.ProductId == productId).ToList();
    }

    public async Task<T> WriteAsync<T>(Func<List<Review>, (T Result, bool Save)> change)
    {
        await fileLock.WaitAsync();

        try
        {
            List<Review> reviews = await ReadAsync();
            (T result, bool save) = change(reviews);

            if (save)
            {
                string json = JsonSerializer.Serialize(reviews, options);
                string temporaryPath = filePath + ".tmp";

                await File.WriteAllTextAsync(temporaryPath, json);
                File.Move(temporaryPath, filePath, true);
            }

            return result;
        }
        finally
        {
            fileLock.Release();
        }
    }

    private async Task<List<Review>> ReadAsync()
    {
        string json = await File.ReadAllTextAsync(filePath);

        if (string.IsNullOrWhiteSpace(json))
        {
            return new List<Review>();
        }

        return JsonSerializer.Deserialize<List<Review>>(json, options) ?? new List<Review>();
    }
}
