namespace BiblioFlow.Desktop.Models;

public sealed class BookCopy
{
    public Guid Id { get; init; }
    public Guid BookId { get; set; }
    public required string InventoryCode { get; set; }
    public required string Location { get; set; }
    public CopyStatus Status { get; set; } = CopyStatus.Available;
    public bool HasLoanHistory { get; set; }
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public string BookTitle { get; set; } = string.Empty;
    public string BookIsbn { get; set; } = string.Empty;

    public string StatusLabel => Status switch
    {
        CopyStatus.Available => "Available",
        CopyStatus.OnLoan => "On Loan",
        CopyStatus.Reserved => "Reserved",
        CopyStatus.UnderRepair => "Under Repair",
        CopyStatus.Withdrawn => "Withdrawn",
        _ => "Available"
    };

    public string LocationDisplay =>
        string.IsNullOrWhiteSpace(Location) ? "Unassigned" : Location;

    public BookCopy Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        InventoryCode = InventoryCode,
        Location = Location,
        Status = Status,
        HasLoanHistory = HasLoanHistory,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        BookTitle = BookTitle,
        BookIsbn = BookIsbn
    };
}
