using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using static BiblioFlow.Desktop.Services.SupabaseRecordMapping;

namespace BiblioFlow.Desktop.Services;

/// <summary>
/// Loans backed by Supabase. Rows are read through PostgREST (RLS: own loans or staff);
/// every state change goes through the create_loan, return_loan and renew_loan RPCs, which
/// own loan dates, copy statuses, sanctions and reservation dispatching.
/// </summary>
public sealed class SupabaseLoanService : ILoanService, IOverdueLoanCountService
{
    private const int RestPageSize = 1000;
    private const int SearchMatchLimit = 100;
    internal const string LoanColumns =
        "id,user_id,copy_id,loan_date,due_date,return_date,renewals_count,status,created_at,updated_at";
    private const string LoanSelect =
        LoanColumns + ",profiles(" + ProfileColumns + "),copies(" + CopyColumns + ",books(id,title,isbn,authors))";

    private static readonly IReadOnlyDictionary<string, Func<Exception>> CreateErrors =
        new Dictionary<string, Func<Exception>>(StringComparer.Ordinal)
        {
            ["Copy not found"] = () => new KeyNotFoundException("The selected physical copy could not be found."),
            ["Borrower must have an active profile"] = () =>
                new InvalidOperationException("Only members with an active account can borrow books."),
            ["Copy is not available for loan"] = () =>
                new InvalidOperationException("Only available physical copies can be loaned."),
            ["Outstanding reservations have priority over a new loan"] = () =>
                new InvalidOperationException("Outstanding reservations have priority over a new loan.")
        };

    private static readonly IReadOnlyDictionary<string, Func<Exception>> ReturnErrors =
        new Dictionary<string, Func<Exception>>(StringComparer.Ordinal)
        {
            ["Loan not found"] = () => new KeyNotFoundException("The selected loan could not be found.")
        };

    private static readonly IReadOnlyDictionary<string, Func<Exception>> RenewErrors =
        new Dictionary<string, Func<Exception>>(StringComparer.Ordinal)
        {
            ["Loan not found"] = () => new KeyNotFoundException("The selected loan could not be found."),
            ["Only current, non-overdue loans can be renewed"] = () =>
                new InvalidOperationException("Only current, non-overdue loans can be renewed."),
            ["Loan renewal limit reached"] = () =>
                new InvalidOperationException(
                    $"This loan has reached the limit of {LoanPolicy.MaximumRenewals} renewals."),
            ["Loans cannot be renewed while the book has active reservations"] = () =>
                new InvalidOperationException("This loan cannot be renewed while the book has active reservations.")
        };

    private readonly SupabaseDataRestClient _dataClient;
    private readonly IUserSessionService _userSessionService;
    private readonly TimeProvider _timeProvider;

    public SupabaseLoanService(
        SupabaseDataRestClient dataClient,
        IUserSessionService userSessionService,
        TimeProvider timeProvider)
    {
        _dataClient = dataClient ?? throw new ArgumentNullException(nameof(dataClient));
        _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<PagedResult<LoanListItem>> GetLoansAsync(
        LoanQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateQuery(query);
        EnsureStaff();

        var now = _timeProvider.GetUtcNow();
        var timestamp = QuoteFilterValue(FormatTimestamp(now));
        var pageSize = Math.Clamp(query.PageSize, 1, RestPageSize);
        var parameters = new Dictionary<string, string>
        {
            ["select"] = LoanSelect,
            ["order"] = $"{GetSortColumn(query.SortField)}.{(query.SortDescending ? "desc" : "asc")},id.asc"
        };
        var logic = new List<string>();

        switch (query.Status)
        {
            case LoanStatus.Active:
                parameters["status"] = "eq.active";
                parameters["due_date"] = $"gte.{FormatTimestamp(now)}";
                break;
            case LoanStatus.Returned:
                parameters["status"] = "eq.returned";
                break;
            case LoanStatus.Overdue:
                logic.Add(OverdueExpression(timestamp));
                break;
        }

        if (query.OverdueOnly && query.Status != LoanStatus.Overdue)
            logic.Add(OverdueExpression(timestamp));

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var (memberIds, copyIds) = await ResolveSearchAsync(query.SearchText, cancellationToken);
            if (memberIds.Count == 0 && copyIds.Count == 0)
                return EmptyPage(pageSize);

            var matches = new List<string>();
            if (memberIds.Count > 0)
                matches.Add($"user_id.{InList(memberIds)}");
            if (copyIds.Count > 0)
                matches.Add($"copy_id.{InList(copyIds)}");
            logic.Add($"or({string.Join(",", matches)})");
        }

        if (logic.Count > 0)
            parameters["and"] = $"({string.Join(",", logic)})";

        var page = await _dataClient.GetPageAsync<LoanRow>(
            "loans",
            parameters,
            query.Page,
            pageSize,
            cancellationToken);

        return new PagedResult<LoanListItem>
        {
            Items = page.Items.Select(row => MapListItem(row, now)).ToArray(),
            TotalCount = page.TotalCount,
            Page = page.Page,
            PageSize = pageSize
        };
    }

    /// <summary>
    /// Exact count of overdue loans: rows already marked overdue plus active loans past their due date
    /// (the maintenance job may not have run yet). Reads one row at most.
    /// </summary>
    public async Task<int> GetOverdueLoanCountAsync(CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        var page = await _dataClient.GetPageAsync<IdRow>(
            "loans",
            new Dictionary<string, string>
            {
                ["select"] = "id",
                ["or"] = $"(status.eq.overdue,and(status.eq.active,due_date.lt.{QuoteFilterValue(FormatTimestamp(_timeProvider.GetUtcNow()))}))"
            },
            1,
            1,
            cancellationToken);
        return page.TotalCount;
    }

    public async Task<LoanListItem?> GetLoanByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (id == Guid.Empty)
            return null;

        var rows = await _dataClient.GetRowsAsync<LoanRow>(
            "loans",
            new Dictionary<string, string>
            {
                ["select"] = LoanSelect,
                ["id"] = $"eq.{id:D}"
            },
            cancellationToken);
        return rows.Count == 0 ? null : MapListItem(rows[0], _timeProvider.GetUtcNow());
    }

    public async Task<IReadOnlyList<MemberProfile>> GetEligibleMembersAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        var rows = await GetAllRowsAsync<ProfileRow>(
            "profiles",
            new Dictionary<string, string>
            {
                ["select"] = ProfileColumns,
                ["status"] = "eq.active",
                ["order"] = "full_name.asc,id.asc"
            },
            cancellationToken);
        return rows.Select(MapProfile).ToArray();
    }

    public async Task<IReadOnlyList<BookCopy>> GetAvailableCopiesAsync(
        CancellationToken cancellationToken = default) =>
        (await GetLoanableCopiesAsync(cancellationToken)).Copies;

    public async Task<LoanableCopies> GetLoanableCopiesAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        var copiesTask = GetAllRowsAsync<CopyRow>(
            "copies",
            new Dictionary<string, string>
            {
                ["select"] = CopyColumns + ",books(id,title,isbn,authors)",
                ["status"] = "eq.available",
                ["order"] = "inventory_code.asc,id.asc"
            },
            cancellationToken);
        var reservedBooksTask = GetAllRowsAsync<BookIdRow>(
            "reservations",
            new Dictionary<string, string>
            {
                ["select"] = "book_id",
                // Only reservations still waiting for a copy take priority; a ready_for_pickup
                // reservation already has its own reserved copy (see create_loan).
                ["status"] = "eq.pending",
                ["order"] = "id.asc"
            },
            cancellationToken);
        await Task.WhenAll(copiesTask, reservedBooksTask);

        // create_loan rejects copies whose book has a pending reservation.
        var booksWithReservations = reservedBooksTask.Result
            .Select(row => ParseId(row.BookId, "reservation book"))
            .ToHashSet();
        var available = copiesTask.Result.Select(row => MapCopy(row, null)).ToArray();
        var loanable = available.Where(copy => !booksWithReservations.Contains(copy.BookId)).ToArray();
        return new LoanableCopies(loanable, available.Length - loanable.Length);
    }

    public async Task<Loan> CreateLoanAsync(
        Guid memberId,
        Guid copyId,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (memberId == Guid.Empty)
            throw new ArgumentException("Select an active member.", nameof(memberId));
        if (copyId == Guid.Empty)
            throw new ArgumentException("Select an available physical copy.", nameof(copyId));

        var row = await InvokeLoanRpcAsync(
            "create_loan",
            new CreateLoanPayload(copyId, memberId),
            CreateErrors,
            cancellationToken);
        return MapLoan(row, _timeProvider.GetUtcNow());
    }

    public async Task<Loan> RegisterReturnAsync(
        Guid loanId,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (loanId == Guid.Empty)
            throw new ArgumentException("A valid loan is required.", nameof(loanId));

        // return_loan silently succeeds for an already returned loan, so check first.
        var current = await GetLoanByIdAsync(loanId, cancellationToken)
                      ?? throw new KeyNotFoundException("The selected loan could not be found.");
        if (current.Status == LoanStatus.Returned)
            throw new InvalidOperationException("This loan has already been returned.");

        var row = await InvokeLoanRpcAsync(
            "return_loan",
            new LoanIdPayload(loanId),
            ReturnErrors,
            cancellationToken);
        return MapLoan(row, _timeProvider.GetUtcNow());
    }

    public async Task<Loan> RenewLoanAsync(
        Guid loanId,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (loanId == Guid.Empty)
            throw new ArgumentException("A valid loan is required.", nameof(loanId));

        var row = await InvokeLoanRpcAsync(
            "renew_loan",
            new LoanIdPayload(loanId),
            RenewErrors,
            cancellationToken);
        return MapLoan(row, _timeProvider.GetUtcNow());
    }

    private async Task<LoanRow> InvokeLoanRpcAsync(
        string functionName,
        object payload,
        IReadOnlyDictionary<string, Func<Exception>> knownErrors,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _dataClient.InvokeRpcAsync<LoanRow>(functionName, payload, cancellationToken);
        }
        catch (SupabaseDataException exception)
        {
            throw MapRpcError(
                exception,
                "Only active librarians or administrators can manage loans.",
                knownErrors);
        }
    }

    private async Task<(IReadOnlyList<Guid> MemberIds, IReadOnlyList<Guid> CopyIds)> ResolveSearchAsync(
        string searchText,
        CancellationToken cancellationToken)
    {
        var pattern = ContainsPattern(searchText);
        var limit = SearchMatchLimit.ToString(System.Globalization.CultureInfo.InvariantCulture);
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

        var copyIds = copiesTask.Result.Select(row => ParseId(row.Id, "copy")).ToHashSet();
        var bookIds = booksTask.Result.Select(row => ParseId(row.Id, "book")).ToArray();
        if (bookIds.Length > 0)
        {
            var bookCopies = await _dataClient.GetRowsAsync<IdRow>(
                "copies",
                new Dictionary<string, string>
                {
                    ["select"] = "id",
                    ["book_id"] = InList(bookIds),
                    ["limit"] = (SearchMatchLimit * 2).ToString(System.Globalization.CultureInfo.InvariantCulture)
                },
                cancellationToken);
            copyIds.UnionWith(bookCopies.Select(row => ParseId(row.Id, "copy")));
        }

        return (membersTask.Result.Select(row => ParseId(row.Id, "profile")).ToArray(), copyIds.ToArray());
    }

    private async Task<IReadOnlyList<T>> GetAllRowsAsync<T>(
        string resource,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        var rows = new List<T>();
        for (var page = 1; ; page++)
        {
            var result = await _dataClient.GetPageAsync<T>(resource, parameters, page, RestPageSize, cancellationToken);
            rows.AddRange(result.Items);
            if (result.Page < page || page * RestPageSize >= result.TotalCount)
                return rows;
        }
    }

    private void EnsureStaff()
    {
        var current = _userSessionService.GetCurrentOperator();
        if (current.Status != ProfileStatus.Active || current.RoleLabel is not ("Librarian" or "Admin"))
            throw new UnauthorizedAccessException("Only active librarians or administrators can manage loans.");
    }

    private static string OverdueExpression(string timestamp) =>
        $"or(status.eq.overdue,and(status.eq.active,due_date.lt.{timestamp}))";

    private static PagedResult<LoanListItem> EmptyPage(int pageSize) => new()
    {
        Items = [],
        TotalCount = 0,
        Page = 1,
        PageSize = pageSize
    };

    private static LoanListItem MapListItem(LoanRow row, DateTimeOffset now) =>
        new(MapLoan(row, now), MapProfile(row.Member), MapCopy(row.Copy, null));

    internal static Loan MapLoan(LoanRow row, DateTimeOffset now)
    {
        var storedStatus = row.Status switch
        {
            "active" => LoanStatus.Active,
            "overdue" => LoanStatus.Overdue,
            "returned" => LoanStatus.Returned,
            _ => throw InvalidData("Supabase returned an unsupported loan status.")
        };

        // The daily maintenance job marks loans overdue; until it runs, derive it from the due date.
        var status = storedStatus == LoanStatus.Active && row.DueDate < now
            ? LoanStatus.Overdue
            : storedStatus;

        return new Loan
        {
            Id = ParseId(row.Id, "loan"),
            MemberId = ParseId(row.UserId, "loan member"),
            CopyId = ParseId(row.CopyId, "loan copy"),
            LoanDate = row.LoanDate.LocalDateTime,
            DueDate = row.DueDate.LocalDateTime,
            ReturnDate = row.ReturnDate?.LocalDateTime,
            RenewalsCount = row.RenewalsCount,
            Status = status,
            CreatedAt = row.CreatedAt.LocalDateTime,
            UpdatedAt = row.UpdatedAt.LocalDateTime
        };
    }

    private static string GetSortColumn(LoanSortField field) => field switch
    {
        LoanSortField.DueDate => "due_date",
        LoanSortField.Member => "profiles(full_name)",
        LoanSortField.Status => "status",
        _ => "loan_date"
    };

    private static void ValidateQuery(LoanQuery query)
    {
        if (query.Page < 1)
            throw new ArgumentOutOfRangeException(nameof(query.Page), "Page must be greater than zero.");
        if (query.PageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(query.PageSize), "Page size must be greater than zero.");
        if (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
            throw new ArgumentOutOfRangeException(nameof(query.Status), "Select a valid loan status.");
        if (!Enum.IsDefined(query.SortField))
            throw new ArgumentOutOfRangeException(nameof(query.SortField), "Select a valid sort field.");
    }

    private sealed record CreateLoanPayload(
        [property: JsonPropertyName("p_copy_id")] Guid CopyId,
        [property: JsonPropertyName("p_user_id")] Guid UserId);

    private sealed record LoanIdPayload(
        [property: JsonPropertyName("p_loan_id")] Guid LoanId);

    private sealed class BookIdRow
    {
        [JsonPropertyName("book_id")]
        public string? BookId { get; init; }
    }

    internal sealed class LoanRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("user_id")]
        public string? UserId { get; init; }

        [JsonPropertyName("copy_id")]
        public string? CopyId { get; init; }

        [JsonPropertyName("loan_date")]
        public DateTimeOffset LoanDate { get; init; }

        [JsonPropertyName("due_date")]
        public DateTimeOffset DueDate { get; init; }

        [JsonPropertyName("return_date")]
        public DateTimeOffset? ReturnDate { get; init; }

        [JsonPropertyName("renewals_count")]
        public int RenewalsCount { get; init; }

        [JsonPropertyName("status")]
        public string? Status { get; init; }

        [JsonPropertyName("created_at")]
        public DateTimeOffset CreatedAt { get; init; }

        [JsonPropertyName("updated_at")]
        public DateTimeOffset UpdatedAt { get; init; }

        [JsonPropertyName("profiles")]
        public ProfileRow? Member { get; init; }

        [JsonPropertyName("copies")]
        public CopyRow? Copy { get; init; }
    }
}
