using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using LumeraBackend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace LumeraBackend.Controllers;

[ApiController]
[Route("api/contact")]
public class ContactController : ControllerBase
{
    private static readonly ConcurrentDictionary<string, DateTime> RecentMessages = new();
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(10);

    private readonly EmailSender emailSender;
    private readonly EmailQueue emailQueue;
    private readonly ILogger<ContactController> logger;

    public ContactController(EmailSender emailSender, EmailQueue emailQueue, ILogger<ContactController> logger)
    {
        this.emailSender = emailSender;
        this.emailQueue = emailQueue;
        this.logger = logger;
    }

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Contact)]
    public async Task<IActionResult> Send(ContactRequest request)
    {
        string fullName = CustomerValidator.CleanName(request.FullName);
        string email = CustomerValidator.CleanEmail(request.Email);
        string subject = CustomerValidator.CleanName(request.Subject);
        string message = (request.Message ?? "").Trim().ReplaceLineEndings("\n");
        var errors = new Dictionary<string, string>();

        AddError(errors, "fullName", CustomerValidator.ValidateName(fullName));
        AddError(errors, "email", CustomerValidator.ValidateEmail(email));

        if (subject.Length < 3 || subject.Length > 120)
        {
            errors["subject"] = "Please enter a subject between 3 and 120 characters.";
        }

        if (message.Length < 10)
        {
            errors["message"] = "Please write a message of at least 10 characters.";
        }
        else if (message.Length > 3000)
        {
            errors["message"] = "Your message can be up to 3000 characters.";
        }

        if (errors.Count > 0)
        {
            return BadRequest(new { message = errors.Values.First(), errors });
        }

        if (!string.IsNullOrWhiteSpace(request.Website))
        {
            return Ok(new { message = "Thank you! Your message has been sent." });
        }

        if (!emailSender.IsConfigured)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "The contact form isn't available right now. Please try again later."
            });
        }

        string fingerprint = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{email.ToUpperInvariant()}\n{subject}\n{message}")
        ));

        foreach (var entry in RecentMessages.Where(item => DateTime.UtcNow - item.Value > DuplicateWindow).ToList())
        {
            RecentMessages.TryRemove(entry.Key, out _);
        }

        if (!RecentMessages.TryAdd(fingerprint, DateTime.UtcNow))
        {
            return Conflict(new { message = "We have already received this message. We'll reply soon." });
        }

        try
        {
            await emailSender.SendAsync(EmailTemplates.ContactMessage(
                emailSender.InboxAddress,
                fullName,
                email,
                subject,
                message
            ), HttpContext.RequestAborted);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            RecentMessages.TryRemove(fingerprint, out _);
            logger.LogError(exception, "Sending a contact message failed.");

            return StatusCode(StatusCodes.Status502BadGateway, new
            {
                message = "We couldn't send your message right now. Please try again in a few minutes."
            });
        }

        emailQueue.Enqueue(EmailTemplates.ContactAcknowledgement(fullName, email, subject));

        return Ok(new { message = "Thank you! Your message has been sent. We'll reply to your email soon." });
    }

    private static void AddError(Dictionary<string, string> errors, string field, string? error)
    {
        if (error != null)
        {
            errors[field] = error;
        }
    }
}

public class ContactRequest
{
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Message { get; set; } = "";
    public string Website { get; set; } = "";
}
