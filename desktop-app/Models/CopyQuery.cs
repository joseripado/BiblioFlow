namespace BiblioFlow.Desktop.Models;

public enum CopySortField
{
    InventoryCode,
    BookTitle,
    Isbn,
    Location,
    Status,
    UpdatedAt
}

public sealed class CopyQuery
{
    public string SearchText { get; init; } = string.Empty;
    public CopyStatus? Status { get; init; }
    public string? Location { get; init; }
    public CopySortField SortField { get; init; } = CopySortField.InventoryCode;
    public bool SortDescending { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
}
