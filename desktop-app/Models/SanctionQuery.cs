namespace BiblioFlow.Desktop.Models;

public enum SanctionSortField
{
    StartDate,
    EndDate,
    Member,
    Status
}

public sealed class SanctionQuery
{
    public string SearchText { get; init; } = string.Empty;
    public SanctionStatus? Status { get; init; }
    public DateTime? StartFrom { get; init; }
    public DateTime? StartThrough { get; init; }
    public SanctionSortField SortField { get; init; } = SanctionSortField.StartDate;
    public bool SortDescending { get; init; } = true;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
}

public sealed record SanctionFilterOption<T>(string Label, T Value);
