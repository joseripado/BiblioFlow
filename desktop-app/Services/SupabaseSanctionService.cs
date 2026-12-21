using BiblioFlow.Desktop.Dao;
using System.Globalization;
using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using static BiblioFlow.Desktop.Services.SupabaseRecordMapping;

namespace BiblioFlow.Desktop.Services;

/// <summary>
/// Read-only sanctions backed by Supabase (RLS: own sanctions or staff). Sanctions are created
/// by return_loan for late returns and expired by the daily maintenance job, which also
/// reactivates profiles; the database exposes no client operation to create, edit, cancel
/// or change the status of a sanction.
/// </summary>
public sealed class SupabaseSanctionService : ISanctionService
{
    private const int RestPageSize = 1000;
    private const int SearchMatchLimit = 100;
    private const string SanctionColumns =
        "id,user_id,loan_id,start_date,end_date,reason,status,created_at,updated_at";
    private const string SanctionSelect =
        SanctionColumns +
        ",profiles(" + ProfileColumns + ")" +
        ",loans(" + SupabaseLoanDao.LoanColumns + ",copies(" + CopyColumns + ",books(id,title,isbn,authors)))";

    private readonly SupabaseDataRestClient _dataClient;
    private readonly IUserSessionService _userSessionService;
    private readonly TimeProvider _timeProvider;

    public SupabaseSanctionService(
        SupabaseDataRestClient dataClient,
        IUserSessionService userSessionService,
        TimeProvider timeProvider)
    {
        _dataClient = dataClient ?? throw new ArgumentNullException(nameof(dataClient));
        _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<PagedResult<SanctionListItem>> GetSanctionsAsync(
        SanctionQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateQuery(query);
        EnsureStaff();

        var now = _timeProvider.GetUtcNow();
        var nowValue = FormatTimestamp(now);
        var pageSize = Math.Clamp(query.PageSize, 1, RestPageSize);
        var parameters = new Dictionary<string, string>
        {
            ["select"] = SanctionSelect,
            ["order"] = $"{GetSortColumn(query.SortField)}.{(query.SortDescending ? "desc" : "asc")},id.asc"
        };
        var logic = new List<string>();

        switch (query.Status)
        {
            case SanctionStatus.Active:
                parameters["status"] = "eq.active";
                parameters["end_date"] = $"gt.{nowValue}";
                break;
            case SanctionStatus.Expired:
                logic.Add($"or(status.eq.expired,and(status.eq.active,end_date.lte.{QuoteFilterValue(nowValue)}))");
                break;
            case SanctionStatus.Cancelled:
                parameters["status"] = "eq.cancelled";
                break;
        }

        if (query.StartFrom.HasValue)
            logic.Add($"start_date.gte.{QuoteFilterValue(FormatTimestamp(StartOfLocalDay(query.StartFrom.Value)))}");
        if (query.StartThrough.HasValue)
        {
            var exclusiveEnd = StartOfLocalDay(query.StartThrough.Value.Date.AddDays(1));
            logic.Add($"start_date.lt.{QuoteFilterValue(FormatTimestamp(exclusiveEnd))}");
        }

        if (!string.IsNullOrWhiteSpace(query.SearchText))
            logic.Add($"or({string.Join(",", await ResolveSearchAsync(query.SearchText.Trim(), cancellationToken))})");

        if (logic.Count > 0)
            parameters["and"] = $"({string.Join(",", logic)})";

        var page = await _dataClient.GetPageAsync<SanctionRow>(
            "sanctions",
            parameters,
            query.Page,
            pageSize,
            cancellationToken);

        return new PagedResult<SanctionListItem>
        {
            Items = page.Items.Select(row => MapListItem(row, now)).ToArray(),
            TotalCount = page.TotalCount,
            Page = page.Page,
            PageSize = pageSize
        };
    }

    public async Task<SanctionListItem?> GetSanctionByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (id == Guid.Empty)
            return null;

        var rows = await _dataClient.GetRowsAsync<SanctionRow>(
            "sanctions",
            new Dictionary<string, string>
            {
                ["select"] = SanctionSelect,
                ["id"] = $"eq.{id:D}"
            },
            cancellationToken);
        return rows.Count == 0 ? null : MapListItem(rows[0], _timeProvider.GetUtcNow());
    }

    /// <summary>
    /// Builds the OR conditions for a search: member name/email, book title or inventory code
    /// (through the related loans), the sanction reason, and exact sanction or loan IDs.
    /// </summary>
    private async Task<IReadOnlyList<string>> ResolveSearchAsync(
        string searchText,
        CancellationToken cancellationToken)
    {
        var pattern = ContainsPattern(searchText);
        var limit = SearchMatchLimit.ToString(CultureInfo.InvariantCulture);
        var conditions = new List<string> { $"reason.ilike.{pattern}" };
        if (Guid.TryParse(searchText, out var exactId))
        {
            conditions.Add($"id.eq.{exactId:D}");
            conditions.Add($"loan_id.eq.{exactId:D}");
        }

        var membersTask = _dataClient.GetRowsAsync<IdRow>(
            "profiles",
            new Dictionary<string, string>
            {
                ["select"] = "id",
                ["or"] = $"(full_name.ilike.{pattern},email.ilike.{pattern})",
                ["limit"] = limit
            },
            cancellationToken);
        var copiesTask = _dataClient.GetRowsAsync<IdRow>(
            "copies",
            new Dictionary<string, string>
            {
                ["select"] = "id",
                ["inventory_code"] = $"ilike.{pattern}",
                ["limit"] = limit
            },
            cancellationToken);
        var booksTask = _dataClient.GetRowsAsync<IdRow>(
            "books",
            new Dictionary<string, string>
            {
                ["select"] = "id",
                ["title"] = $"ilike.{pattern}",
                ["limit"] = limit
            },
            cancellationToken);
        await Task.WhenAll(membersTask, copiesTask, booksTask);

        if (membersTask.Result.Count > 0)
            conditions.Add($"user_id.{InList(membersTask.Result.Select(row => ParseId(row.Id, "profile")))}");

        var copyIds = copiesTask.Result.Select(row => ParseId(row.Id, "copy")).ToHashSet();
        if (booksTask.Result.Count > 0)
        {
            var bookCopies = await _dataClient.GetRowsAsync<IdRow>(
                "copies",
                new Dictionary<string, string>
                {
                    ["select"] = "id",
                    ["book_id"] = InList(booksTask.Result.Select(row => ParseId(row.Id, "book"))),
                    ["limit"] = (SearchMatchLimit * 2).ToString(CultureInfo.InvariantCulture)
                },
                cancellationToken);
            copyIds.UnionWith(bookCopies.Select(row => ParseId(row.Id, "copy")));
        }

        if (copyIds.Count > 0)
        {
            var loans = await _dataClient.GetRowsAsync<IdRow>(
                "loans",
                new Dictionary<string, string>
                {
                    ["select"] = "id",
                    ["copy_id"] = InList(copyIds),
                    ["limit"] = (SearchMatchLimit * 2).ToString(CultureInfo.InvariantCulture)
                },
                cancellationToken);
            if (loans.Count > 0)
                conditions.Add($"loan_id.{InList(loans.Select(row => ParseId(row.Id, "loan")))}");
        }

        return conditions;
    }

    private void EnsureStaff()
    {
        var current = _userSessionService.GetCurrentOperator();
        if (current.Status != ProfileStatus.Active || current.RoleLabel is not ("Librarian" or "Admin"))
            throw new UnauthorizedAccessException("Only active library staff can view sanctions.");
    }

    private static DateTimeOffset StartOfLocalDay(DateTime date) =>
        new(DateTime.SpecifyKind(date.Date, DateTimeKind.Local));

    private static SanctionListItem MapListItem(SanctionRow row, DateTimeOffset now)
    {
        var sanction = MapSanction(row, now);
        var member = MapProfile(row.Member);
        var loanRow = row.Loan ?? throw InvalidData("Supabase did not return the sanction's source loan.");
        var loan = SupabaseLoanDao.MapLoan(loanRow, now);
        if (loan.Id != sanction.LoanId || loan.MemberId != sanction.UserId || member.Id != sanction.UserId)
            throw InvalidData("Supabase returned a sanction that does not match its loan or member.");

        return new SanctionListItem(sanction, member, new LoanListItem(loan, member, MapCopy(loanRow.Copy, null)));
    }

    private static Sanction MapSanction(SanctionRow row, DateTimeOffset now)
    {
        var status = row.Status switch
        {
            "active" => SanctionStatus.Active,
            "expired" => SanctionStatus.Expired,
            "cancelled" => SanctionStatus.Cancelled,
            _ => throw InvalidData("Supabase returned an unsupported sanction status.")
        };

        // daily_library_maintenance expires sanctions whose end date has passed; until it runs,
        // present them as expired.
        if (status == SanctionStatus.Active && row.EndDate <= now)
            status = SanctionStatus.Expired;

        return new Sanction
        {
            Id = ParseId(row.Id, "sanction"),
            UserId = ParseId(row.UserId, "sanction member"),
            LoanId = ParseId(row.LoanId, "sanction loan"),
            StartDate = row.StartDate.ToLocalTime(),
            EndDate = row.EndDate.ToLocalTime(),
            Reason = RequireText(row.Reason, "sanction reason"),
            Status = status,
            CreatedAt = row.CreatedAt.ToLocalTime(),
            UpdatedAt = row.UpdatedAt.ToLocalTime()
        };
    }

    private static string GetSortColumn(SanctionSortField field) => field switch
    {
        SanctionSortField.EndDate => "end_date",
        SanctionSortField.Member => "profiles(full_name)",
        SanctionSortField.Status => "status",
        _ => "start_date"
    };

    private static void ValidateQuery(SanctionQuery query)
    {
        if (query.Page < 1)
            throw new ArgumentOutOfRangeException(nameof(query.Page), "Page must be greater than zero.");
        if (query.PageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(query.PageSize), "Page size must be greater than zero.");
        if (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
            throw new ArgumentOutOfRangeException(nameof(query.Status), "Select a valid sanction status.");
        if (!Enum.IsDefined(query.SortField))
            throw new ArgumentOutOfRangeException(nameof(query.SortField), "Select a valid sort field.");
        if (query.StartFrom.HasValue &&
            query.StartThrough.HasValue &&
            query.StartFrom.Value.Date > query.StartThrough.Value.Date)
        {
            throw new ArgumentException("The end date must be on or after the start date.");
        }
    }

    private sealed class SanctionRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("user_id")]
        public string? UserId { get; init; }

        [JsonPropertyName("loan_id")]
        public string? LoanId { get; init; }

        [JsonPropertyName("start_date")]
        public DateTimeOffset StartDate { get; init; }

        [JsonPropertyName("end_date")]
        public DateTimeOffset EndDate { get; init; }

        [JsonPropertyName("reason")]
        public string? Reason { get; init; }

        [JsonPropertyName("status")]
        public string? Status { get; init; }

        [JsonPropertyName("created_at")]
        public DateTimeOffset CreatedAt { get; init; }

        [JsonPropertyName("updated_at")]
        public DateTimeOffset UpdatedAt { get; init; }

        [JsonPropertyName("profiles")]
        public ProfileRow? Member { get; init; }

        [JsonPropertyName("loans")]
        public SupabaseLoanDao.LoanRow? Loan { get; init; }
    }
}
