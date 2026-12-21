using LumeraBackend.Models;
using LumeraBackend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LumeraBackend.Controllers;

[ApiController]
[Route("api/admin/customers")]
[Authorize(Roles = "Admin")]
public class AdminCustomersController : ControllerBase
{
    private readonly CustomerStore customerStore;
    private readonly StoreData storeData;

    public AdminCustomersController(CustomerStore customerStore, StoreData storeData)
    {
        this.customerStore = customerStore;
        this.storeData = storeData;
    }

    [HttpGet]
    public async Task<IActionResult> GetCustomers([FromQuery] string? search)
    {
        string term = (search ?? "").Trim();
        List<Order> orders = await storeData.ReadOrdersAsync();
        ILookup<Guid, Order> ordersByCustomer = orders
            .Where(order => order.CustomerId != null)
            .ToLookup(order => order.CustomerId!.Value);

        var customers = (await customerStore.GetAllAsync())
            .Where(customer =>
                term == "" ||
                customer.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                customer.Email.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(customer => customer.CreatedAt)
            .Select(customer =>
            {
                List<Order> customerOrders = ordersByCustomer[customer.Id].ToList();

                return new
                {
                    id = customer.Id,
                    fullName = customer.FullName,
                    email = customer.Email,
                    createdAt = customer.CreatedAt,
                    isDisabled = customer.IsDisabled,
                    orderCount = customerOrders.Count,
                    totalSpent = customerOrders.Where(order => order.Status != "Cancelled").Sum(order => order.Total),
                    lastOrderAt = customerOrders.Count == 0 ? (DateTime?)null : customerOrders.Max(order => order.CreatedAt)
                };
            })
            .ToList();

        Response.Headers.CacheControl = "no-store";

        return Ok(customers);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetCustomer(Guid id)
    {
        Customer? customer = await customerStore.FindByIdAsync(id);

        if (customer == null)
        {
            return NotFound(new { message = "Customer not found." });
        }

        List<Order> orders = (await storeData.ReadOrdersAsync())
            .Where(order => order.CustomerId == id)
            .OrderByDescending(order => order.CreatedAt)
            .ToList();

        Response.Headers.CacheControl = "no-store";

        return Ok(new
        {
            id = customer.Id,
            fullName = customer.FullName,
            email = customer.Email,
            createdAt = customer.CreatedAt,
            updatedAt = customer.UpdatedAt,
            isDisabled = customer.IsDisabled,
            orderCount = orders.Count,
            totalSpent = orders.Where(order => order.Status != "Cancelled").Sum(order => order.Total),
            orders = orders.Select(order => new
            {
                id = order.Id,
                createdAt = order.CreatedAt,
                status = order.Status,
                total = order.Total,
                itemCount = order.Items.Sum(item => item.Quantity),
                address = order.Address
            })
        });
    }

    [HttpPut("{id:guid}/status")]
    public async Task<IActionResult> UpdateStatus(Guid id, UpdateCustomerStatusRequest request)
    {
        CustomerUpdateResult result = await customerStore.UpdateAsync(id, customer =>
        {
            if (customer.IsDisabled != request.IsDisabled)
            {
                customer.IsDisabled = request.IsDisabled;
                customer.SecurityStamp = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
            }
        });

        if (result == CustomerUpdateResult.NotFound)
        {
            return NotFound(new { message = "Customer not found." });
        }

        return Ok(new
        {
            message = request.IsDisabled
                ? "The account has been disabled and signed out."
                : "The account has been enabled.",
            isDisabled = request.IsDisabled
        });
    }
}
