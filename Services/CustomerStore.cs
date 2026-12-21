using System.Text.Json;
using LumeraBackend.Models;

namespace LumeraBackend.Services;

public class CustomerStore
{
    private readonly string filePath;
    private readonly SemaphoreSlim fileLock = new(1, 1);

    private readonly JsonSerializerOptions options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public CustomerStore(IWebHostEnvironment environment)
    {
        string folderPath = Path.Combine(environment.ContentRootPath, "Data");

        Directory.CreateDirectory(folderPath);

        filePath = Path.Combine(folderPath, "customers.json");

        if (!File.Exists(filePath))
        {
            File.WriteAllText(filePath, "[]");
        }
    }

    public static string NormalizeEmail(string email)
    {
        return email.Trim().ToUpperInvariant();
    }

    public async Task<Customer?> FindByIdAsync(Guid id)
    {
        List<Customer> customers = await ReadLockedAsync();

        return customers.FirstOrDefault(customer => customer.Id == id);
    }

    public async Task<Customer?> FindByEmailAsync(string email)
    {
        string normalizedEmail = NormalizeEmail(email);
        List<Customer> customers = await ReadLockedAsync();

        return customers.FirstOrDefault(
            customer => customer.NormalizedEmail == normalizedEmail
        );
    }

    public async Task<List<Customer>> GetAllAsync()
    {
        return await ReadLockedAsync();
    }

    public async Task<Customer?> FindByResetTokenHashAsync(string tokenHash)
    {
        List<Customer> customers = await ReadLockedAsync();

        return customers.FirstOrDefault(customer =>
            customer.PasswordResetTokenHash != null &&
            customer.PasswordResetTokenHash == tokenHash
        );
    }

    public async Task<bool> TryAddAsync(Customer customer)
    {
        await fileLock.WaitAsync();

        try
        {
            List<Customer> customers = await ReadAsync();

            if (customers.Any(existing =>
                existing.NormalizedEmail == customer.NormalizedEmail))
            {
                return false;
            }

            while (customers.Any(existing => existing.Id == customer.Id))
            {
                customer.Id = Guid.NewGuid();
            }

            customers.Add(customer);
            await SaveAsync(customers);

            return true;
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task<CustomerUpdateResult> UpdateAsync(
        Guid id,
        Action<Customer> applyChanges)
    {
        await fileLock.WaitAsync();

        try
        {
            List<Customer> customers = await ReadAsync();
            Customer? customer = customers.FirstOrDefault(item => item.Id == id);

            if (customer == null)
            {
                return CustomerUpdateResult.NotFound;
            }

            applyChanges(customer);

            if (customers.Any(other =>
                other.Id != id &&
                other.NormalizedEmail == customer.NormalizedEmail))
            {
                return CustomerUpdateResult.EmailTaken;
            }

            customer.UpdatedAt = DateTime.UtcNow;
            await SaveAsync(customers);

            return CustomerUpdateResult.Updated;
        }
        finally
        {
            fileLock.Release();
        }
    }

    private async Task<List<Customer>> ReadLockedAsync()
    {
        await fileLock.WaitAsync();

        try
        {
            return await ReadAsync();
        }
        finally
        {
            fileLock.Release();
        }
    }

    private async Task<List<Customer>> ReadAsync()
    {
        string json = await File.ReadAllTextAsync(filePath);

        if (string.IsNullOrWhiteSpace(json))
        {
            return new List<Customer>();
        }

        return JsonSerializer.Deserialize<List<Customer>>(json, options)
               ?? new List<Customer>();
    }

    private async Task SaveAsync(List<Customer> customers)
    {
        string json = JsonSerializer.Serialize(customers, options);
        string temporaryPath = filePath + ".tmp";

        await File.WriteAllTextAsync(temporaryPath, json);
        File.Move(temporaryPath, filePath, true);
    }
}

public enum CustomerUpdateResult
{
    Updated,
    NotFound,
    EmailTaken
}
