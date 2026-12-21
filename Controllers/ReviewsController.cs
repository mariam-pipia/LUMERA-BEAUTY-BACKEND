using LumeraBackend.Models;
using LumeraBackend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LumeraBackend.Controllers;

[ApiController]
[Route("api/products/{productId:int}/reviews")]
public class ReviewsController : ControllerBase
{
    private readonly ReviewStore reviewStore;
    private readonly CustomerStore customerStore;
    private readonly StoreData storeData;

    public ReviewsController(ReviewStore reviewStore, CustomerStore customerStore, StoreData storeData)
    {
        this.reviewStore = reviewStore;
        this.customerStore = customerStore;
        this.storeData = storeData;
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetReviews(int productId, [FromQuery] string? sort)
    {
        if (!await ProductExistsAsync(productId))
        {
            return NotFound(new { message = "Product not found." });
        }

        Customer? viewer = await CustomerAuthentication.GetSignedInCustomerAsync(HttpContext);
        List<Review> reviews = await reviewStore.GetForProductAsync(productId);
        Dictionary<Guid, Customer> authors = new();

        foreach (Guid customerId in reviews.Select(review => review.CustomerId).Distinct())
        {
            Customer? author = await customerStore.FindByIdAsync(customerId);

            if (author != null && !author.IsDisabled)
            {
                authors[customerId] = author;
            }
        }

        List<Review> visible = reviews.Where(review => authors.ContainsKey(review.CustomerId)).ToList();
        HashSet<Guid> buyers = await GetBuyersAsync(productId);

        IEnumerable<Review> ordered = sort == "highest"
            ? visible.OrderByDescending(review => review.Rating).ThenByDescending(review => review.CreatedAt)
            : sort == "lowest"
                ? visible.OrderBy(review => review.Rating).ThenByDescending(review => review.CreatedAt)
                : visible.OrderByDescending(review => review.CreatedAt);

        List<ReviewResponse> items = ordered
            .Select(review => ToResponse(review, authors[review.CustomerId], buyers, viewer))
            .ToList();

        Response.Headers.CacheControl = "no-store";

        return Ok(new
        {
            productId,
            count = visible.Count,
            average = visible.Count == 0 ? 0 : Math.Round(visible.Average(review => review.Rating), 1),
            distribution = Enumerable.Range(1, 5)
                .Reverse()
                .Select(stars => new { stars, count = visible.Count(review => review.Rating == stars) }),
            canReview = viewer != null && visible.All(review => review.CustomerId != viewer.Id),
            signedIn = viewer != null,
            reviews = items
        });
    }

    [HttpPost]
    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme, Roles = CustomerAuthentication.Role)]
    [EnableRateLimiting(RateLimitPolicies.Reviews)]
    public async Task<IActionResult> CreateReview(int productId, SaveReviewRequest request)
    {
        Guid? customerId = CustomerAuthentication.GetCustomerId(User);

        if (customerId == null)
        {
            return Unauthorized(new { message = "Please log in to write a review." });
        }

        if (!await ProductExistsAsync(productId))
        {
            return NotFound(new { message = "Product not found." });
        }

        var (cleaned, errors) = Validate(request);

        if (errors.Count > 0)
        {
            return BadRequest(new { message = errors.Values.First(), errors });
        }

        Review? created = await reviewStore.WriteAsync(reviews =>
        {
            if (reviews.Any(review => review.ProductId == productId && review.CustomerId == customerId))
            {
                return ((Review?)null, false);
            }

            var review = new Review
            {
                Id = Guid.NewGuid(),
                ProductId = productId,
                CustomerId = customerId.Value,
                Rating = cleaned.Rating,
                Title = cleaned.Title,
                Comment = cleaned.Comment,
                CreatedAt = DateTime.UtcNow
            };

            reviews.Add(review);

            return ((Review?)review, true);
        });

        if (created == null)
        {
            return Conflict(new { message = "You have already reviewed this product. You can edit your review instead." });
        }

        return StatusCode(StatusCodes.Status201Created, new { message = "Thank you for your review!" });
    }

    [HttpPut("mine")]
    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme, Roles = CustomerAuthentication.Role)]
    [EnableRateLimiting(RateLimitPolicies.Reviews)]
    public async Task<IActionResult> UpdateMyReview(int productId, SaveReviewRequest request)
    {
        Guid? customerId = CustomerAuthentication.GetCustomerId(User);

        if (customerId == null)
        {
            return Unauthorized(new { message = "Please log in again." });
        }

        var (cleaned, errors) = Validate(request);

        if (errors.Count > 0)
        {
            return BadRequest(new { message = errors.Values.First(), errors });
        }

        bool updated = await reviewStore.WriteAsync(reviews =>
        {
            Review? review = reviews.FirstOrDefault(item =>
                item.ProductId == productId && item.CustomerId == customerId
            );

            if (review == null)
            {
                return (false, false);
            }

            review.Rating = cleaned.Rating;
            review.Title = cleaned.Title;
            review.Comment = cleaned.Comment;
            review.UpdatedAt = DateTime.UtcNow;

            return (true, true);
        });

        return updated
            ? Ok(new { message = "Your review has been updated." })
            : NotFound(new { message = "You haven't reviewed this product yet." });
    }

    [HttpDelete("mine")]
    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme, Roles = CustomerAuthentication.Role)]
    public async Task<IActionResult> DeleteMyReview(int productId)
    {
        Guid? customerId = CustomerAuthentication.GetCustomerId(User);

        if (customerId == null)
        {
            return Unauthorized(new { message = "Please log in again." });
        }

        bool deleted = await reviewStore.WriteAsync(reviews =>
        {
            int removed = reviews.RemoveAll(item =>
                item.ProductId == productId && item.CustomerId == customerId
            );

            return (removed > 0, removed > 0);
        });

        return deleted
            ? Ok(new { message = "Your review has been deleted." })
            : NotFound(new { message = "You haven't reviewed this product yet." });
    }

    private async Task<bool> ProductExistsAsync(int productId)
    {
        return (await storeData.ReadProductsAsync()).Any(product => product.Id == productId);
    }

    private async Task<HashSet<Guid>> GetBuyersAsync(int productId)
    {
        return (await storeData.ReadOrdersAsync())
            .Where(order =>
                order.CustomerId != null &&
                order.Status != "Cancelled" &&
                order.Items.Any(item => item.ProductId == productId))
            .Select(order => order.CustomerId!.Value)
            .ToHashSet();
    }

    private static ReviewResponse ToResponse(Review review, Customer author, HashSet<Guid> buyers, Customer? viewer)
    {
        string[] parts = author.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string displayName = parts.Length > 1
            ? $"{parts[0]} {char.ToUpperInvariant(parts[^1][0])}."
            : parts.FirstOrDefault() ?? "Customer";

        return new ReviewResponse
        {
            Id = review.Id,
            AuthorName = displayName,
            Rating = review.Rating,
            Title = review.Title,
            Comment = review.Comment,
            CreatedAt = review.CreatedAt,
            UpdatedAt = review.UpdatedAt,
            VerifiedPurchase = buyers.Contains(review.CustomerId),
            IsMine = viewer != null && viewer.Id == review.CustomerId
        };
    }

    private static (SaveReviewRequest Cleaned, Dictionary<string, string> Errors) Validate(SaveReviewRequest request)
    {
        var errors = new Dictionary<string, string>();
        var cleaned = new SaveReviewRequest
        {
            Rating = request.Rating,
            Title = CustomerValidator.CleanName(request.Title),
            Comment = (request.Comment ?? "").Trim().ReplaceLineEndings("\n")
        };

        if (cleaned.Rating < 1 || cleaned.Rating > 5)
        {
            errors["rating"] = "Please choose a rating from 1 to 5 stars.";
        }

        if (cleaned.Title.Length > 80)
        {
            errors["title"] = "The title can be up to 80 characters.";
        }

        if (cleaned.Comment.Length < 10)
        {
            errors["comment"] = "Please write at least 10 characters.";
        }
        else if (cleaned.Comment.Length > 1500)
        {
            errors["comment"] = "Your review can be up to 1500 characters.";
        }

        return (cleaned, errors);
    }
}
