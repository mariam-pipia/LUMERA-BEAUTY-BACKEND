using LumeraBackend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace LumeraBackend.Controllers;

[ApiController]
[Route("api/site")]
public class SiteController : ControllerBase
{
    private readonly IOptionsMonitor<StoreSettings> settings;
    private readonly EmailSender emailSender;

    public SiteController(IOptionsMonitor<StoreSettings> settings, EmailSender emailSender)
    {
        this.settings = settings;
        this.emailSender = emailSender;
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Get()
    {
        StoreSettings store = settings.CurrentValue;

        var socials = new Dictionary<string, string>
        {
            ["instagram"] = store.Instagram,
            ["facebook"] = store.Facebook,
            ["tiktok"] = store.TikTok,
            ["pinterest"] = store.Pinterest
        }
        .Where(item => Uri.TryCreate(item.Value, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps)
        .ToDictionary(item => item.Key, item => item.Value);

        return Ok(new
        {
            supportEmail = store.SupportEmail,
            businessHours = store.BusinessHours,
            socials,
            shippingCost = store.ShippingCost,
            freeShippingFrom = store.FreeShippingFrom,
            contactFormEnabled = emailSender.IsConfigured,
            passwordResetEnabled = emailSender.IsConfigured,
            paymentMethod = OrdersController.PaymentOnDelivery
        });
    }
}
