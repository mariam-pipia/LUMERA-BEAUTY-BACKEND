using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using LumeraBackend.Models;

namespace LumeraBackend.Services;

public static class CustomerAuthentication
{
    public const string Scheme = "LumeraCustomer";
    public const string Role = "Customer";
    public const string SecurityStampClaim = "lumera:security_stamp";
    public const string RateLimitPolicy = RateLimitPolicies.CustomerAuthentication;

    public static ClaimsPrincipal CreatePrincipal(Customer customer)
    {
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, customer.Id.ToString()),
            new Claim(ClaimTypes.Role, Role),
            new Claim(SecurityStampClaim, customer.SecurityStamp)
        };

        return new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme));
    }

    public static Task SignInAsync(HttpContext httpContext, Customer customer)
    {
        return httpContext.SignInAsync(
            Scheme,
            CreatePrincipal(customer),
            new AuthenticationProperties
            {
                IsPersistent = true,
                AllowRefresh = true
            }
        );
    }

    public static Guid? GetCustomerId(ClaimsPrincipal? principal)
    {
        if (principal == null || !principal.IsInRole(Role))
        {
            return null;
        }

        string? value = principal.FindFirstValue(ClaimTypes.NameIdentifier);

        return Guid.TryParse(value, out Guid id) ? id : null;
    }

    public static async Task<Customer?> GetSignedInCustomerAsync(HttpContext httpContext)
    {
        AuthenticateResult result = await httpContext.AuthenticateAsync(Scheme);

        if (!result.Succeeded)
        {
            return null;
        }

        Guid? customerId = GetCustomerId(result.Principal);

        if (customerId == null)
        {
            return null;
        }

        CustomerStore store = httpContext.RequestServices.GetRequiredService<CustomerStore>();
        Customer? customer = await store.FindByIdAsync(customerId.Value);

        return customer == null || customer.IsDisabled ? null : customer;
    }

    public static void Configure(CookieAuthenticationOptions options)
    {
        options.Cookie.Name = "Lumera.Customer";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.SlidingExpiration = true;

        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };

        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };

        options.Events.OnValidatePrincipal = ValidatePrincipalAsync;
    }

    private static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        Guid? customerId = GetCustomerId(context.Principal);
        string? stamp = context.Principal?.FindFirstValue(SecurityStampClaim);

        CustomerStore store = context.HttpContext.RequestServices.GetRequiredService<CustomerStore>();

        Customer? customer = customerId == null
            ? null
            : await store.FindByIdAsync(customerId.Value);

        if (customer == null || customer.IsDisabled || stamp != customer.SecurityStamp)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(Scheme);
        }
    }
}
