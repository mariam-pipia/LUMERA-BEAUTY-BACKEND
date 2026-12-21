namespace LumeraBackend.Models;

public class Review
{
    public Guid Id { get; set; }
    public int ProductId { get; set; }
    public Guid CustomerId { get; set; }
    public int Rating { get; set; }
    public string Title { get; set; } = "";
    public string Comment { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}

public class SaveReviewRequest
{
    public int Rating { get; set; }
    public string Title { get; set; } = "";
    public string Comment { get; set; } = "";
}

public class ReviewResponse
{
    public Guid Id { get; set; }
    public string AuthorName { get; set; } = "";
    public int Rating { get; set; }
    public string Title { get; set; } = "";
    public string Comment { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public bool VerifiedPurchase { get; set; }
    public bool IsMine { get; set; }
}
