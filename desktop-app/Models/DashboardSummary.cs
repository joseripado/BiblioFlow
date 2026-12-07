namespace BiblioFlow.Desktop.Models;

public sealed class DashboardSummary
{
    public int TotalBooks { get; init; }
    public int TotalCopies { get; init; }
    public int AvailableCopies { get; init; }
    public int ActiveLoans { get; init; }
    public int OverdueLoans { get; init; }
    public int PendingReservations { get; init; }
    public int ReadyReservations { get; init; }
}
