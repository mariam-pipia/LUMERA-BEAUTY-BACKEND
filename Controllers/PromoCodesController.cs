using System.Text.RegularExpressions;
using LumeraBackend.Models;
using LumeraBackend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace LumeraBackend.Controllers;

[ApiController]
[Route("api/promo-codes")]
public partial class PromoCodesController : ControllerBase
{
    private readonly StoreData storeData;
    private readonly StoreSettings settings;

    public PromoCodesController(StoreData storeData, IOptions<StoreSettings> settings)
    {
        this.storeData = storeData;
        this.settings = settings.Value;
    }

    [HttpPost("validate")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.PromoCodes)]
    public async Task<IActionResult> Validate(ValidatePromoCodeRequest request)
    {
        if (PricingService.NormalizeCode(request.Code) == "")
        {
            return BadRequest(new { message = "Please enter a promo code." });
        }

        PricingResult pricing = PricingService.Calculate(
            request.Items,
            await storeData.ReadProductsAsync(),
            await storeData.ReadPromoCodesAsync(),
            request.Code,
            settings,
            DateTime.UtcNow
        );

        if (!pricing.Succeeded)
        {
            return StatusCode(pricing.StatusCode, new
            {
                message = pricing.Error,
                field = pricing.ErrorField
            });
        }

        PriceQuote quote = pricing.Quote!;

        return Ok(new
        {
            code = quote.PromoCode!.Code,
            description = PricingService.Describe(quote.PromoCode),
            subtotal = quote.Subtotal,
            discount = quote.Discount,
            shippingCost = quote.ShippingCost,
            total = quote.Total
        });
    }

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetAll()
    {
        List<PromoCode> promoCodes = await storeData.ReadPromoCodesAsync();

        return Ok(promoCodes.OrderByDescending(promo => promo.CreatedAt));
    }

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(SavePromoCodeRequest request)
    {
        Dictionary<string, string> errors = ValidateRequest(request);

        if (errors.Count > 0)
        {
            return BadRequest(new { message = errors.Values.First(), errors });
        }

        return await storeData.WriteAsync<IActionResult>(async () =>
        {
            List<PromoCode> promoCodes = await storeData.ReadPromoCodesAsync();
            string code = PricingService.NormalizeCode(request.Code);

            if (promoCodes.Any(promo => promo.Code == code))
            {
                return Conflict(new { message = "A promo code with this name already exists." });
            }

            var promo = new PromoCode
            {
                Id = promoCodes.Count == 0 ? 1 : promoCodes.Max(item => item.Id) + 1,
                Code = code,
                CreatedAt = DateTime.UtcNow
            };

            Apply(promo, request);
            promoCodes.Add(promo);
            await storeData.SavePromoCodesAsync(promoCodes);

            return Ok(promo);
        });
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(int id, SavePromoCodeRequest request)
    {
        Dictionary<string, string> errors = ValidateRequest(request);

        if (errors.Count > 0)
        {
            return BadRequest(new { message = errors.Values.First(), errors });
        }

        return await storeData.WriteAsync<IActionResult>(async () =>
        {
            List<PromoCode> promoCodes = await storeData.ReadPromoCodesAsync();
            PromoCode? promo = promoCodes.FirstOrDefault(item => item.Id == id);
            string code = PricingService.NormalizeCode(request.Code);

            if (promo == null)
            {
                return NotFound(new { message = "Promo code not found." });
            }

            if (promoCodes.Any(item => item.Id != id && item.Code == code))
            {
                return Conflict(new { message = "A promo code with this name already exists." });
            }

            promo.Code = code;
            Apply(promo, request);
            await storeData.SavePromoCodesAsync(promoCodes);

            return Ok(promo);
        });
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(int id)
    {
        return await storeData.WriteAsync<IActionResult>(async () =>
        {
            List<PromoCode> promoCodes = await storeData.ReadPromoCodesAsync();
            PromoCode? promo = promoCodes.FirstOrDefault(item => item.Id == id);

            if (promo == null)
            {
                return NotFound(new { message = "Promo code not found." });
            }

            promoCodes.Remove(promo);
            await storeData.SavePromoCodesAsync(promoCodes);

            return Ok(new { message = "Promo code deleted." });
        });
    }

    private static void Apply(PromoCode promo, SavePromoCodeRequest request)
    {
        promo.DiscountType = request.DiscountType == PromoCode.Fixed ? PromoCode.Fixed : PromoCode.Percentage;
        promo.Value = request.Value;
        promo.MinimumOrderAmount = request.MinimumOrderAmount;
        promo.ExpiresAt = request.ExpiresAt?.ToUniversalTime();
        promo.UsageLimit = request.UsageLimit;
        promo.IsActive = request.IsActive;
    }

    private static Dictionary<string, string> ValidateRequest(SavePromoCodeRequest request)
    {
        var errors = new Dictionary<string, string>();
        string code = PricingService.NormalizeCode(request.Code);

        if (!CodePattern().IsMatch(code))
        {
            errors["code"] = "Use 3 to 30 letters, numbers, dashes or underscores.";
        }

        if (request.DiscountType != PromoCode.Percentage && request.DiscountType != PromoCode.Fixed)
        {
            errors["discountType"] = "Choose a percentage or a fixed discount.";
        }
        else if (request.DiscountType == PromoCode.Percentage && (request.Value <= 0 || request.Value > 100))
        {
            errors["value"] = "A percentage discount must be between 1 and 100.";
        }
        else if (request.DiscountType == PromoCode.Fixed && (request.Value <= 0 || request.Value > 100000))
        {
            errors["value"] = "A fixed discount must be greater than 0.";
        }

        if (request.MinimumOrderAmount < 0)
        {
            errors["minimumOrderAmount"] = "The minimum order amount cannot be negative.";
        }

        if (request.UsageLimit.HasValue && request.UsageLimit.Value < 1)
        {
            errors["usageLimit"] = "The usage limit must be at least 1, or left empty for no limit.";
        }

        return errors;
    }

    [GeneratedRegex("^[A-Z0-9_-]{3,30}$")]
    private static partial Regex CodePattern();
}
