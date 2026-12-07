using System.Globalization;

namespace BiblioFlow.Desktop.Models;

public enum ReportType
{
    Circulation,
    Inventory,
    Reservations,
    Sanctions,
    Members
}

public enum ReportSortField
{
    Name,
    ActivityDate,
    Status,
    PrimaryValue,
    SecondaryValue
}

public sealed class ReportQuery
{
    public ReportType Type { get; init; } = ReportType.Circulation;
    public string SearchText { get; init; } = string.Empty;
    public string? FilterValue { get; init; }
    public DateTime? FromDate { get; init; }
    public DateTime? ThroughDate { get; init; }
    public ReportSortField SortField { get; init; } = ReportSortField.PrimaryValue;
    public bool SortDescending { get; init; } = true;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
}

public sealed record ReportTypeOption(string Label, ReportType Value);
public sealed record ReportFilterOption(string Label, string? Value);

public sealed record ReportMetric(string Label, int Value)
{
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");
    public string ValueFormatted => Value.ToString("N0", EnglishCulture);
}

public sealed class ReportRow
{
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");

    public Guid Id { get; init; }
    public required string Name { get; init; }
    public required string Details { get; init; }
    public DateTimeOffset? ActivityDate { get; init; }
    public required string Status { get; init; }
    public int PrimaryValue { get; init; }
    public int SecondaryValue { get; init; }

    public string ActivityDateFormatted =>
        ActivityDate?.ToString("MMM d, yyyy", EnglishCulture) ?? "—";
    public string PrimaryValueFormatted => PrimaryValue.ToString("N0", EnglishCulture);
    public string SecondaryValueFormatted => SecondaryValue.ToString("N0", EnglishCulture);
}

public sealed class ReportResult
{
    public required ReportType Type { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string SearchPlaceholder { get; init; }
    public required string NameColumnHeader { get; init; }
    public required string DetailsColumnHeader { get; init; }
    public required string DateColumnHeader { get; init; }
    public required string StatusColumnHeader { get; init; }
    public required string PrimaryValueColumnHeader { get; init; }
    public required string SecondaryValueColumnHeader { get; init; }
    public required IReadOnlyList<ReportFilterOption> FilterOptions { get; init; }
    public required IReadOnlyList<ReportMetric> Metrics { get; init; }
    public required IReadOnlyList<ReportRow> Items { get; init; }
    public int TotalCount { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
}

public static class ReportCatalog
{
    private static readonly IReadOnlyList<ReportTypeOption> Types =
    [
        new("Circulation by Title", ReportType.Circulation),
        new("Collection Inventory", ReportType.Inventory),
        new("Reservation Activity", ReportType.Reservations),
        new("Sanction History", ReportType.Sanctions),
        new("Member Accounts", ReportType.Members)
    ];

    private static readonly IReadOnlyList<ReportFilterOption> AllFilters =
    [
        new("All Filters", null)
    ];

    public static IReadOnlyList<ReportTypeOption> ReportTypes => Types;

    public static bool SupportsDateRange(ReportType type) =>
        type != ReportType.Inventory;

    public static IReadOnlyList<ReportFilterOption> GetFilters(ReportType type) =>
        type switch
        {
            ReportType.Circulation =>
            [
                new("All Loan Statuses", null),
                new("Active", LoanStatus.Active.ToString()),
                new("Overdue", LoanStatus.Overdue.ToString()),
                new("Returned", LoanStatus.Returned.ToString())
            ],
            ReportType.Inventory =>
            [
                new("All Copy Statuses", null),
                new("Available", CopyStatus.Available.ToString()),
                new("On Loan", CopyStatus.OnLoan.ToString()),
                new("Reserved", CopyStatus.Reserved.ToString()),
                new("Under Repair", CopyStatus.UnderRepair.ToString()),
                new("Withdrawn", CopyStatus.Withdrawn.ToString())
            ],
            ReportType.Reservations =>
            [
                new("All Reservation Statuses", null),
                new("Pending", ReservationStatus.Pending.ToString()),
                new("Ready for Pickup", ReservationStatus.ReadyForPickup.ToString()),
                new("Completed", ReservationStatus.Completed.ToString()),
                new("Expired", ReservationStatus.Expired.ToString()),
                new("Cancelled", ReservationStatus.Cancelled.ToString())
            ],
            ReportType.Sanctions =>
            [
                new("All Sanction Statuses", null),
                new("Active", SanctionStatus.Active.ToString()),
                new("Expired", SanctionStatus.Expired.ToString()),
                new("Cancelled", SanctionStatus.Cancelled.ToString())
            ],
            ReportType.Members =>
            [
                new("All Member Filters", null),
                new("Active Accounts", $"status:{ProfileStatus.Active}"),
                new("Sanctioned Accounts", $"status:{ProfileStatus.Sanctioned}"),
                new("Deregistered Accounts", $"status:{ProfileStatus.Deregistered}"),
                new("Member Role", $"role:{ProfileRole.Member}"),
                new("Librarian Role", $"role:{ProfileRole.Librarian}"),
                new("Admin Role", $"role:{ProfileRole.Admin}")
            ],
            _ => AllFilters
        };

    public static string GetSearchPlaceholder(ReportType type) =>
        type switch
        {
            ReportType.Circulation => "Search by title, member, inventory code or ISBN...",
            ReportType.Inventory => "Search by title, author, ISBN, location or inventory code...",
            ReportType.Reservations => "Search by title, member, ISBN or inventory code...",
            ReportType.Sanctions => "Search by member, book, inventory code or reason...",
            ReportType.Members => "Search by member name or email...",
            _ => "Search report data..."
        };

    public static string GetCopyStatusLabel(CopyStatus status) =>
        status switch
        {
            CopyStatus.Available => "Available",
            CopyStatus.OnLoan => "On Loan",
            CopyStatus.Reserved => "Reserved",
            CopyStatus.UnderRepair => "Under Repair",
            CopyStatus.Withdrawn => "Withdrawn",
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
        };
}
