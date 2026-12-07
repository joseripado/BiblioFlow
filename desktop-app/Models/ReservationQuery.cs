namespace BiblioFlow.Desktop.Models;

public enum ReservationSortField
{
    RequestedAt,
    PickupDeadline,
    Member,
    BookTitle,
    Status,
    QueueSequence
}

public sealed class ReservationQuery
{
    public string SearchText { get; init; } = string.Empty;
    public ReservationStatus? Status { get; init; }
    public DateTime? RequestedFrom { get; init; }
    public DateTime? RequestedThrough { get; init; }
    public ReservationSortField SortField { get; init; } = ReservationSortField.RequestedAt;
    public bool SortDescending { get; init; } = true;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
}

public sealed record ReservationFilterOption<T>(string Label, T Value);
