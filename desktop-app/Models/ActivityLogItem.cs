namespace BiblioFlow.Desktop.Models;

public enum ActivityKind
{
    LoanCreated,
    LoanReturned,
    ReservationReady,
    CopyRegistered,
    SanctionApplied
}

public sealed class ActivityLogItem
{
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public required string TimeAgo { get; init; }
    public required ActivityKind Kind { get; init; }
    public required string IconKey { get; init; }
}
