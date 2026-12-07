namespace BiblioFlow.Desktop.Models;

public enum BookSortField
{
    Title,
    Authors,
    Isbn,
    CategoryName,
    Publisher,
    PublicationYear
}

public sealed class BookQuery
{
    public string SearchText { get; init; } = string.Empty;
    public Guid? CategoryId { get; init; }
    public BookSortField SortField { get; init; } = BookSortField.Title;
    public bool SortDescending { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
}

public sealed class PagedResult<T>
{
    public required IReadOnlyList<T> Items { get; init; }
    public required int TotalCount { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }

    public int TotalPages => TotalCount == 0
        ? 1
        : (int)Math.Ceiling(TotalCount / (double)Math.Max(1, PageSize));
}
