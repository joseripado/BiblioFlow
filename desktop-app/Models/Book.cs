namespace BiblioFlow.Desktop.Models;

public sealed class Book
{
    public Guid Id { get; init; }
    public string Title { get; set; } = string.Empty;
    public string Authors { get; set; } = string.Empty;
    public string Isbn { get; set; } = string.Empty;
    public string? Publisher { get; set; }
    public int? PublicationYear { get; set; }
    public Guid? CategoryId { get; set; }
    public string CategoryName { get; set; } = "Uncategorized";
    public string Language { get; set; } = "es";
    public string? Description { get; set; }
    public string? CoverImageUrl { get; set; }
    public int TotalCopies { get; set; }
    public int AvailableCopies { get; set; }
    public bool HasCompleteCopyCounts { get; set; } = true;
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public string PublisherDisplay => string.IsNullOrWhiteSpace(Publisher) ? "—" : Publisher;
    public string PublicationYearDisplay => PublicationYear?.ToString() ?? "—";
    public string DescriptionDisplay => string.IsNullOrWhiteSpace(Description)
        ? "No synopsis registered."
        : Description;

    public Book Clone() => new()
    {
        Id = Id,
        Title = Title,
        Authors = Authors,
        Isbn = Isbn,
        Publisher = Publisher,
        PublicationYear = PublicationYear,
        CategoryId = CategoryId,
        CategoryName = CategoryName,
        Language = Language,
        Description = Description,
        CoverImageUrl = CoverImageUrl,
        TotalCopies = TotalCopies,
        AvailableCopies = AvailableCopies,
        HasCompleteCopyCounts = HasCompleteCopyCounts,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };
}
