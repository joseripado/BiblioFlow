namespace BiblioFlow.Desktop.Models;

public sealed class DashboardData
{
    public required DashboardSummary Summary { get; init; }
    public required IReadOnlyList<RecentLoanItem> RecentLoans { get; init; }
    public required IReadOnlyList<LibraryNotice> Notices { get; init; }
    public required IReadOnlyList<ActivityLogItem> RecentActivities { get; init; }
    public required DateTime LastUpdatedAt { get; init; }
}
