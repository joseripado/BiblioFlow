namespace BiblioFlow.Desktop.Models;

public enum LoanSortField
{
    LoanDate,
    DueDate,
    Member,
    Status
}

public sealed class LoanQuery
{
    public string SearchText { get; init; } = string.Empty;
    public LoanStatus? Status { get; init; }
    public bool OverdueOnly { get; init; }
    public LoanSortField SortField { get; init; } = LoanSortField.LoanDate;
    public bool SortDescending { get; init; } = true;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
}

public sealed record LoanFilterOption<T>(string Label, T Value);
