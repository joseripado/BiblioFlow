using BiblioFlow.Desktop.Dao;
using System.Globalization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using static BiblioFlow.Desktop.Services.SupabaseRecordMapping;

namespace BiblioFlow.Desktop.Services;

/// <summary>
/// Library-wide dashboard built from exact PostgREST counts on the books, copies, loans and
/// reservations tables (staff RLS). get_user_dashboard is not used because it is scoped to a
/// single user. The schema has no activity log or notifications table, so recent activity is
/// not reported and notices are derived only from the current counts.
/// </summary>
public sealed class SupabaseDashboardService : IDashboardService
{
    public const string RecentActivityUnavailableMessage =
        "Recent activity is not available: the library database does not keep an activity history.";

    private const int RecentLoanLimit = 8;
    private const int DueSoonDays = 3;
    private const int ExpiringReservationHours = 24;
    private const string RecentLoanSelect =
        SupabaseLoanDao.LoanColumns +
        ",profiles(" + ProfileColumns + "),copies(" + CopyColumns + ",books(id,title,isbn,authors))";

    private readonly SupabaseDataRestClient _dataClient;
    private readonly IUserSessionService _userSessionService;
    private readonly TimeProvider _timeProvider;

    public SupabaseDashboardService(
        SupabaseDataRestClient dataClient,
        IUserSessionService userSessionService,
        TimeProvider timeProvider)
    {
        _dataClient = dataClient ?? throw new ArgumentNullException(nameof(dataClient));
        _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<DashboardData> GetDashboardDataAsync(CancellationToken cancellationToken = default)
    {
        var current = _userSessionService.GetCurrentOperator();
        if (current.Status != ProfileStatus.Active || current.RoleLabel is not ("Librarian" or "Admin"))
        {
            throw new UnauthorizedAccessException(
                "Library statistics are available only to active librarians and administrators.");
        }

        var now = _timeProvider.GetUtcNow();
        var nowValue = FormatTimestamp(now);
        var quotedNow = QuoteFilterValue(nowValue);
        var localNow = TimeZoneInfo.ConvertTime(now, _timeProvider.LocalTimeZone);
        var startOfToday = new DateTimeOffset(localNow.Date, localNow.Offset);
        var startOfTomorrow = startOfToday.AddDays(1);
        var startOfMonth = new DateTimeOffset(new DateTime(localNow.Year, localNow.Month, 1), localNow.Offset);
        var expiringLimit = QuoteFilterValue(FormatTimestamp(now.AddHours(ExpiringReservationHours)));

        var totalBooks = CountAsync("books", [], cancellationToken);
        var booksThisMonth = CountAsync(
            "books",
            [("created_at", $"gte.{FormatTimestamp(startOfMonth)}")],
            cancellationToken);
        var totalCopies = CountAsync("copies", [], cancellationToken);
        var availableCopies = CountAsync("copies", [("status", "eq.available")], cancellationToken);
        var underRepairCopies = CountAsync("copies", [("status", "eq.under_repair")], cancellationToken);
        var outstandingLoans = CountAsync("loans", [("status", "in.(active,overdue)")], cancellationToken);
        var overdueLoans = CountAsync(
            "loans",
            [("or", $"(status.eq.overdue,and(status.eq.active,due_date.lt.{quotedNow}))")],
            cancellationToken);
        var loansDueToday = CountAsync(
            "loans",
            [
                ("status", "in.(active,overdue)"),
                ("and", $"(due_date.gte.{QuoteFilterValue(FormatTimestamp(startOfToday))},due_date.lt.{QuoteFilterValue(FormatTimestamp(startOfTomorrow))})")
            ],
            cancellationToken);
        var pendingReservations = CountAsync("reservations", [("status", "eq.pending")], cancellationToken);
        var readyReservations = CountAsync(
            "reservations",
            [("status", "eq.ready_for_pickup"), ("pickup_deadline", $"gt.{nowValue}")],
            cancellationToken);
        var expiringReservations = CountAsync(
            "reservations",
            [
                ("status", "eq.ready_for_pickup"),
                ("and", $"(pickup_deadline.gt.{quotedNow},pickup_deadline.lte.{expiringLimit})")
            ],
            cancellationToken);
        var recentLoans = _dataClient.GetRowsAsync<SupabaseLoanDao.LoanRow>(
            "loans",
            new Dictionary<string, string>
            {
                ["select"] = RecentLoanSelect,
                ["order"] = "loan_date.desc,id.desc",
                ["limit"] = RecentLoanLimit.ToString(CultureInfo.InvariantCulture)
            },
            cancellationToken);

        await Task.WhenAll(
            totalBooks, booksThisMonth, totalCopies, availableCopies, underRepairCopies,
            outstandingLoans, overdueLoans, loansDueToday, pendingReservations,
            readyReservations, expiringReservations, recentLoans);

        var summary = new DashboardSummary
        {
            TotalBooks = totalBooks.Result,
            TotalCopies = totalCopies.Result,
            AvailableCopies = availableCopies.Result,
            ActiveLoans = outstandingLoans.Result,
            OverdueLoans = overdueLoans.Result,
            PendingReservations = pendingReservations.Result + readyReservations.Result,
            ReadyReservations = readyReservations.Result,
            BooksAddedThisMonth = booksThisMonth.Result,
            UnderRepairCopies = underRepairCopies.Result,
            LoansDueToday = loansDueToday.Result
        };

        return new DashboardData
        {
            Summary = summary,
            RecentLoans = recentLoans.Result.Select(row => MapRecentLoan(row, now)).ToArray(),
            Notices = BuildNotices(summary, expiringReservations.Result),
            RecentActivities = [],
            RecentActivityUnavailableMessage = RecentActivityUnavailableMessage,
            LastUpdatedAt = localNow.DateTime
        };
    }

    private async Task<int> CountAsync(
        string resource,
        IReadOnlyList<(string Key, string Value)> filters,
        CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string> { ["select"] = "id" };
        foreach (var (key, value) in filters)
            parameters[key] = value;

        var page = await _dataClient.GetPageAsync<IdRow>(resource, parameters, 1, 1, cancellationToken);
        return page.TotalCount;
    }

    private static RecentLoanItem MapRecentLoan(SupabaseLoanDao.LoanRow row, DateTimeOffset now)
    {
        var loan = SupabaseLoanDao.MapLoan(row, now);
        var member = MapProfile(row.Member);
        var copy = MapCopy(row.Copy, null);
        var status = loan.Status switch
        {
            LoanStatus.Returned => LoanVisualStatus.Returned,
            LoanStatus.Overdue => LoanVisualStatus.Overdue,
            _ when row.DueDate <= now.AddDays(DueSoonDays) => LoanVisualStatus.DueSoon,
            _ => LoanVisualStatus.Active
        };

        return new RecentLoanItem
        {
            LoanCode = $"LN-{loan.Id.ToString("N")[..8].ToUpperInvariant()}",
            MemberName = member.FullName,
            MemberEmail = member.EmailDisplay,
            BookTitle = copy.BookTitle,
            InventoryCode = copy.InventoryCode,
            LoanDate = loan.LoanDate,
            DueDate = loan.DueDate,
            Status = status
        };
    }

    private static IReadOnlyList<LibraryNotice> BuildNotices(DashboardSummary summary, int expiringReservations)
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        var notices = new List<LibraryNotice>();
        if (summary.OverdueLoans > 0)
        {
            notices.Add(new LibraryNotice
            {
                Title = summary.OverdueLoans == 1
                    ? "1 overdue loan requires follow-up"
                    : $"{summary.OverdueLoans.ToString("N0", culture)} overdue loans require follow-up",
                Description = "Late returns automatically generate a sanction for the member.",
                TimestampLabel = "Current data",
                Severity = NoticeSeverity.Critical,
                ActionLabel = "View Loans",
                TargetSection = NavigationSection.Loans
            });
        }

        if (expiringReservations > 0)
        {
            notices.Add(new LibraryNotice
            {
                Title = expiringReservations == 1
                    ? "1 ready reservation expires within 24 hours"
                    : $"{expiringReservations.ToString("N0", culture)} ready reservations expire within 24 hours",
                Description = $"Reserved copies must be picked up within {LoanPolicy.ReservationPickupHours} hours of assignment.",
                TimestampLabel = "Current data",
                Severity = NoticeSeverity.Warning,
                ActionLabel = "Go to Reservations",
                TargetSection = NavigationSection.Reservations
            });
        }

        if (summary.UnderRepairCopies is > 0)
        {
            notices.Add(new LibraryNotice
            {
                Title = summary.UnderRepairCopies == 1
                    ? "1 copy under repair"
                    : $"{summary.UnderRepairCopies.Value.ToString("N0", culture)} copies under repair",
                Description = "Copies under repair are excluded from lending until they are available again.",
                TimestampLabel = "Current data",
                Severity = NoticeSeverity.Info,
                ActionLabel = "View Copies",
                TargetSection = NavigationSection.Copies
            });
        }

        return notices;
    }
}
