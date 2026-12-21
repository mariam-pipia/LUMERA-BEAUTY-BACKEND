using LumeraBackend.Models;
using LumeraBackend.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using System.Text;

namespace LumeraBackend.Controllers;

[ApiController]
[Route("api/customers")]
public class CustomersController : ControllerBase
{
    private const int ResetLinkMinutes = 30;

    private readonly CustomerStore customerStore;
    private readonly IPasswordHasher<Customer> passwordHasher;
    private readonly EmailSender emailSender;
    private readonly EmailQueue emailQueue;
    private readonly StoreSettings settings;

    public CustomersController(
        CustomerStore customerStore,
        IPasswordHasher<Customer> passwordHasher,
        EmailSender emailSender,
        EmailQueue emailQueue,
        IOptions<StoreSettings> settings)
    {
        this.customerStore = customerStore;
        this.passwordHasher = passwordHasher;
        this.emailSender = emailSender;
        this.emailQueue = emailQueue;
        this.settings = settings.Value;
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting(CustomerAuthentication.RateLimitPolicy)]
    public async Task<IActionResult> Register(RegisterCustomerRequest request)
    {
        string fullName = CustomerValidator.CleanName(request.FullName);
        string email = CustomerValidator.CleanEmail(request.Email);
        var errors = new Dictionary<string, string>();

        AddError(errors, "fullName", CustomerValidator.ValidateName(fullName));
        AddError(errors, "email", CustomerValidator.ValidateEmail(email));
        AddError(errors, "password", CustomerValidator.ValidatePassword(request.Password));

        if (string.IsNullOrEmpty(request.ConfirmPassword))
        {
            errors["confirmPassword"] = "Please confirm your password.";
        }
        else if (request.Password != request.ConfirmPassword)
        {
            errors["confirmPassword"] = "Passwords do not match.";
        }

        if (errors.Count > 0)
        {
            return ValidationFailed(errors);
        }

        var customer = new Customer
        {
            Id = Guid.NewGuid(),
            FullName = fullName,
            Email = email,
            NormalizedEmail = CustomerStore.NormalizeEmail(email),
            SecurityStamp = NewSecurityStamp(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        customer.PasswordHash = passwordHasher.HashPassword(customer, request.Password);

        if (!await customerStore.TryAddAsync(customer))
        {
            return EmailAlreadyRegistered();
        }

        await CustomerAuthentication.SignInAsync(HttpContext, customer);

        return StatusCode(StatusCodes.Status201Created, new
        {
            message = "Your account has been created.",
            customer = CustomerResponse.From(customer)
        });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(CustomerAuthentication.RateLimitPolicy)]
    public async Task<IActionResult> Login(LoginCustomerRequest request)
    {
        string email = CustomerValidator.CleanEmail(request.Email);
        string password = request.Password ?? "";

        if (email.Length == 0 || password.Length == 0)
        {
            return ValidationFailed(new Dictionary<string, string>
            {
                ["form"] = "Please enter your email and password."
            });
        }

        Customer? customer = await customerStore.FindByEmailAsync(email);

        if (customer == null)
        {
            passwordHasher.HashPassword(new Customer(), password);
            return IncorrectCredentials();
        }

        PasswordVerificationResult result = passwordHasher.VerifyHashedPassword(
            customer,
            customer.PasswordHash,
            password
        );

        if (result == PasswordVerificationResult.Failed)
        {
            return IncorrectCredentials();
        }

        if (customer.IsDisabled)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "This account has been disabled. Please use the contact form if you think this is a mistake."
            });
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            await customerStore.UpdateAsync(customer.Id, stored =>
            {
                stored.PasswordHash = passwordHasher.HashPassword(stored, password);
            });
        }

        await CustomerAuthentication.SignInAsync(HttpContext, customer);

        return Ok(new
        {
            message = "Welcome back!",
            customer = CustomerResponse.From(customer)
        });
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CustomerAuthentication.Scheme);

        return Ok(new
        {
            message = "You have been logged out."
        });
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting(CustomerAuthentication.RateLimitPolicy)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request)
    {
        string email = CustomerValidator.CleanEmail(request.Email);
        string? emailError = CustomerValidator.ValidateEmail(email);

        if (emailError != null)
        {
            return ValidationFailed(new Dictionary<string, string> { ["email"] = emailError });
        }

        if (!emailSender.IsConfigured)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "Password reset by email isn't available yet. Please try again later."
            });
        }

        Customer? customer = await customerStore.FindByEmailAsync(email);

        if (customer != null && !customer.IsDisabled)
        {
            string token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

            await customerStore.UpdateAsync(customer.Id, stored =>
            {
                stored.PasswordResetTokenHash = HashToken(token);
                stored.PasswordResetExpiresAt = DateTime.UtcNow.AddMinutes(ResetLinkMinutes);
            });

            string link = $"{settings.ResolveFrontendUrl(Request)}/reset-password.html?token={Uri.EscapeDataString(token)}";

            emailQueue.Enqueue(EmailTemplates.PasswordReset(customer, link, ResetLinkMinutes));
        }

        return Ok(new
        {
            message = "If an account exists for this email, we've sent a link to reset your password. Please check your inbox."
        });
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting(CustomerAuthentication.RateLimitPolicy)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request)
    {
        var errors = new Dictionary<string, string>();

        AddError(errors, "newPassword", CustomerValidator.ValidatePassword(request.NewPassword));

        if (string.IsNullOrEmpty(request.ConfirmNewPassword))
        {
            errors["confirmNewPassword"] = "Please confirm your new password.";
        }
        else if (request.NewPassword != request.ConfirmNewPassword)
        {
            errors["confirmNewPassword"] = "Passwords do not match.";
        }

        if (errors.Count > 0)
        {
            return ValidationFailed(errors);
        }

        string token = (request.Token ?? "").Trim();
        Customer? customer = token.Length is >= 20 and <= 200
            ? await customerStore.FindByResetTokenHashAsync(HashToken(token))
            : null;

        if (customer == null ||
            customer.IsDisabled ||
            customer.PasswordResetExpiresAt == null ||
            customer.PasswordResetExpiresAt.Value < DateTime.UtcNow)
        {
            return BadRequest(new
            {
                message = "This reset link is invalid or has expired. Please request a new one.",
                expired = true
            });
        }

        string securityStamp = NewSecurityStamp();

        await customerStore.UpdateAsync(customer.Id, stored =>
        {
            stored.PasswordHash = passwordHasher.HashPassword(stored, request.NewPassword);
            stored.SecurityStamp = securityStamp;
            stored.PasswordResetTokenHash = null;
            stored.PasswordResetExpiresAt = null;
        });

        return Ok(new
        {
            message = "Your password has been changed. You can now log in with your new password."
        });
    }

    [HttpGet("me")]
    [AllowAnonymous]
    public async Task<IActionResult> Me()
    {
        Customer? customer = await CustomerAuthentication.GetSignedInCustomerAsync(HttpContext);

        Response.Headers.CacheControl = "no-store";

        if (customer == null)
        {
            return Ok(new
            {
                authenticated = false
            });
        }

        return Ok(new
        {
            authenticated = true,
            customer = CustomerResponse.From(customer)
        });
    }

    [HttpPut("me")]
    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme, Roles = CustomerAuthentication.Role)]
    public async Task<IActionResult> UpdateProfile(UpdateCustomerProfileRequest request)
    {
        Customer? customer = await GetCurrentCustomerAsync();

        if (customer == null)
        {
            return Unauthorized(new { message = "Please log in again." });
        }

        string fullName = CustomerValidator.CleanName(request.FullName);
        string email = CustomerValidator.CleanEmail(request.Email);
        var errors = new Dictionary<string, string>();

        AddError(errors, "fullName", CustomerValidator.ValidateName(fullName));
        AddError(errors, "email", CustomerValidator.ValidateEmail(email));

        string normalizedEmail = CustomerStore.NormalizeEmail(email);
        bool emailChanged = normalizedEmail != customer.NormalizedEmail;

        if (emailChanged && !errors.ContainsKey("email"))
        {
            if (string.IsNullOrEmpty(request.CurrentPassword))
            {
                errors["currentPassword"] = "Enter your current password to change your email.";
            }
            else if (!PasswordMatches(customer, request.CurrentPassword))
            {
                errors["currentPassword"] = "Your current password is incorrect.";
            }
        }

        if (errors.Count > 0)
        {
            return ValidationFailed(errors);
        }

        CustomerUpdateResult result = await customerStore.UpdateAsync(customer.Id, stored =>
        {
            stored.FullName = fullName;
            stored.Email = email;
            stored.NormalizedEmail = normalizedEmail;
        });

        if (result == CustomerUpdateResult.EmailTaken)
        {
            return EmailAlreadyRegistered();
        }

        if (result == CustomerUpdateResult.NotFound)
        {
            return Unauthorized(new { message = "Please log in again." });
        }

        Customer? updated = await customerStore.FindByIdAsync(customer.Id);

        return Ok(new
        {
            message = "Your details have been updated.",
            customer = CustomerResponse.From(updated!)
        });
    }

    [HttpPut("me/password")]
    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme, Roles = CustomerAuthentication.Role)]
    [EnableRateLimiting(CustomerAuthentication.RateLimitPolicy)]
    public async Task<IActionResult> ChangePassword(ChangeCustomerPasswordRequest request)
    {
        Customer? customer = await GetCurrentCustomerAsync();

        if (customer == null)
        {
            return Unauthorized(new { message = "Please log in again." });
        }

        var errors = new Dictionary<string, string>();

        if (string.IsNullOrEmpty(request.CurrentPassword))
        {
            errors["currentPassword"] = "Please enter your current password.";
        }
        else if (!PasswordMatches(customer, request.CurrentPassword))
        {
            errors["currentPassword"] = "Your current password is incorrect.";
        }

        AddError(errors, "newPassword", CustomerValidator.ValidatePassword(request.NewPassword));

        if (!errors.ContainsKey("newPassword") &&
            request.NewPassword == request.CurrentPassword)
        {
            errors["newPassword"] = "Your new password must be different from the current one.";
        }

        if (string.IsNullOrEmpty(request.ConfirmNewPassword))
        {
            errors["confirmNewPassword"] = "Please confirm your new password.";
        }
        else if (request.NewPassword != request.ConfirmNewPassword)
        {
            errors["confirmNewPassword"] = "Passwords do not match.";
        }

        if (errors.Count > 0)
        {
            return ValidationFailed(errors);
        }

        string securityStamp = NewSecurityStamp();

        CustomerUpdateResult result = await customerStore.UpdateAsync(customer.Id, stored =>
        {
            stored.PasswordHash = passwordHasher.HashPassword(stored, request.NewPassword);
            stored.SecurityStamp = securityStamp;
            stored.PasswordResetTokenHash = null;
            stored.PasswordResetExpiresAt = null;
        });

        if (result != CustomerUpdateResult.Updated)
        {
            return Unauthorized(new { message = "Please log in again." });
        }

        customer.SecurityStamp = securityStamp;
        await CustomerAuthentication.SignInAsync(HttpContext, customer);

        return Ok(new
        {
            message = "Your password has been changed. Other devices have been signed out."
        });
    }

    private async Task<Customer?> GetCurrentCustomerAsync()
    {
        Guid? customerId = CustomerAuthentication.GetCustomerId(User);

        return customerId == null
            ? null
            : await customerStore.FindByIdAsync(customerId.Value);
    }

    private static string HashToken(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    private bool PasswordMatches(Customer customer, string password)
    {
        return passwordHasher.VerifyHashedPassword(
            customer,
            customer.PasswordHash,
            password
        ) != PasswordVerificationResult.Failed;
    }

    private static string NewSecurityStamp()
    {
        return Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
    }

    private static void AddError(Dictionary<string, string> errors, string field, string? error)
    {
        if (error != null)
        {
            errors[field] = error;
        }
    }

    private BadRequestObjectResult ValidationFailed(Dictionary<string, string> errors)
    {
        return BadRequest(new
        {
            message = errors.Values.First(),
            errors
        });
    }

    private ConflictObjectResult EmailAlreadyRegistered()
    {
        return Conflict(new
        {
            message = "An account with this email already exists.",
            errors = new Dictionary<string, string>
            {
                ["email"] = "An account with this email already exists."
            }
        });
    }

    private UnauthorizedObjectResult IncorrectCredentials()
    {
        return Unauthorized(new
        {
            message = "Incorrect email or password."
        });
    }
}
