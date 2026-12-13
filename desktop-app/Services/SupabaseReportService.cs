using System.Globalization;
using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using static BiblioFlow.Desktop.Services.SupabaseRecordMapping;

namespace BiblioFlow.Desktop.Services;

/// <summary>
/// Reports backed by Supabase. The database exposes no aggregate RPCs, so each report applies its
/// date, status and search filters on the server, reads only the columns it needs in pages of at most
/// 1,000 rows, and aggregates locally. A report whose filtered source exceeds
/// <see cref="MaximumReportRecords"/> rows is rejected instead of being truncated, so every total is exact.
/// </summary>
public sealed class SupabaseReportService : IReportService
{
    public const int MaximumReportRecords = 10_000;

    public static readonly string TooManyRecordsMessage =
        $"This report would include more than {MaximumReportRecords.ToString("N0", CultureInfo.GetCultureInfo("en-US"))} records. " +
        "Narrow the date range, filter or search and try again.";

    private const int RestPageSize = 1000;
    private const int SearchMatchLimit = 100;

    private readonly SupabaseDataRestClient _dataClient;
    private readonly IUserSessionService _userSessionService;
    private readonly TimeProvider _timeProvider;

    public SupabaseReportService(
        SupabaseDataRestClient dataClient,
        IUserSessionService userSessionService,
        TimeProvider timeProvider)
    {
        _dataClient = dataClient ?? throw new ArgumentNullException(nameof(dataClient));
        _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<ReportResult> GetReportAsync(
        ReportQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateQuery(query);
        EnsureStaff();

        var now = _timeProvider.GetUtcNow();
        return query.Type switch
        {
            ReportType.Circulation => await GetCirculationReportAsync(query, now, cancellationToken),
            ReportType.Inventory => await GetInventoryReportAsync(query, cancellationToken),
            ReportType.Reservations => await GetReservationReportAsync(query, now, cancellationToken),
            ReportType.Sanctions => await GetSanctionReportAsync(query, now, cancellationToken),
            ReportType.Members => await GetMemberReportAsync(query, now, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(query.Type), "Select a valid report.")
        };
    }

    // ---------- Circulation ----------

    private async Task<ReportResult> GetCirculationReportAsync(
        ReportQuery query,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var filter = new FilterBuilder("id,loan_date,due_date,status,copies(book_id,books(id,title,isbn))");
        filter.AddDateRange("loan_date", query);
        var quotedNow = QuoteFilterValue(FormatTimestamp(now));
        switch (query.FilterValue)
        {
            case nameof(LoanStatus.Active):
                filter.Equal("status", "eq.active");
                filter.Logic($"due_date.gte.{quotedNow}");
                break;
            case nameof(LoanStatus.Overdue):
                filter.Logic($"or(status.eq.overdue,and(status.eq.active,due_date.lt.{quotedNow}))");
                break;
            case nameof(LoanStatus.Returned):
                filter.Equal("status", "eq.returned");
                break;
        }

        IReadOnlyList<CirculationRow> loans = [];
        if (await AddSearchAsync(filter, query.SearchText, SearchTargets.Members | SearchTargets.Copies | SearchTargets.BooksViaCopies, cancellationToken))
            loans = await FetchBoundedAsync<CirculationRow>("loans", filter, cancellationToken);

        var items = loans.Select(row =>
        {
            var book = row.Copy?.Book ?? throw InvalidData("Supabase did not return the loaned catalog book.");
            return (
                BookId: ParseId(book.Id, "book"),
                Title: RequireText(book.Title, "book title"),
                Isbn: RequireText(book.Isbn, "ISBN"),
                row.LoanDate,
                Status: EffectiveLoanStatus(row.Status, row.DueDate, now));
        }).ToArray();

        var rows = items
            .GroupBy(item => item.BookId)
            .Select(group =>
            {
                var latest = group.MaxBy(item => item.LoanDate);
                var active = group.Count(item => item.Status == LoanStatus.Active);
                var overdue = group.Count(item => item.Status == LoanStatus.Overdue);
                var returned = group.Count(item => item.Status == LoanStatus.Returned);
                return new ReportRow
                {
                    Id = group.Key,
                    Name = latest.Title,
                    Details = $"ISBN {latest.Isbn}",
                    ActivityDate = latest.LoanDate.ToLocalTime(),
                    Status = $"{active} active · {overdue} overdue · {returned} returned",
                    PrimaryValue = group.Count(),
                    SecondaryValue = overdue
                };
            });

        return CreateResult(
            query,
            "Circulation by Title",
            "Loan counts grouped by catalog title and loan date.",
            "BOOK TITLE",
            "ISBN",
            "LATEST LOAN",
            "LOAN STATUS MIX",
            "LOANS",
            "OVERDUE",
            [
                new("Loans", items.Length),
                new("Active", items.Count(item => item.Status == LoanStatus.Active)),
                new("Overdue", items.Count(item => item.Status == LoanStatus.Overdue)),
                new("Returned", items.Count(item => item.Status == LoanStatus.Returned))
            ],
            rows);
    }

    // ---------- Inventory ----------

    private async Task<ReportResult> GetInventoryReportAsync(
        ReportQuery query,
        CancellationToken cancellationToken)
    {
        var copyFilter = new FilterBuilder("id,book_id,inventory_code,location,status");
        if (query.FilterValue is not null)
            copyFilter.Equal("status", $"eq.{ToDatabaseCopyStatus(Enum.Parse<CopyStatus>(query.FilterValue))}");

        var booksTask = FetchBoundedAsync<InventoryBookRow>(
            "books",
            new FilterBuilder("id,title,authors,isbn,category:categories(name)"),
            cancellationToken);
        var copiesTask = FetchBoundedAsync<InventoryCopyRow>("copies", copyFilter, cancellationToken);
        await Task.WhenAll(booksTask, copiesTask);

        var copiesByBook = copiesTask.Result
            .Select(row => (
                BookId: ParseId(row.BookId, "copy book"),
                InventoryCode: RequireText(row.InventoryCode, "inventory code"),
                Location: RequireText(row.Location, "copy location"),
                Status: ParseCopyStatus(row.Status)))
            .ToLookup(copy => copy.BookId);
        var bookIds = booksTask.Result.Select(row => ParseId(row.Id, "book")).ToHashSet();
        if (copiesByBook.Any(group => !bookIds.Contains(group.Key)))
            throw InvalidData("Supabase returned a physical copy that references a missing catalog title.");

        var search = query.SearchText.Trim();
        var rows = new List<ReportRow>();
        var included = new List<CopyStatus>();
        foreach (var book in booksTask.Result)
        {
            var bookId = ParseId(book.Id, "book");
            var title = RequireText(book.Title, "book title");
            var isbn = RequireText(book.Isbn, "ISBN");
            var category = string.IsNullOrWhiteSpace(book.Category?.Name) ? "Uncategorized" : book.Category!.Name!;
            var titleMatches = search.Length == 0 ||
                               Contains(title, search) || Contains(book.Authors, search) ||
                               Contains(isbn, search) || Contains(category, search);
            var copies = copiesByBook[bookId];
            if (!titleMatches)
                copies = copies.Where(copy => Contains(copy.InventoryCode, search) || Contains(copy.Location, search));

            var matching = copies.Select(copy => copy.Status).ToArray();
            if (matching.Length == 0 && (query.FilterValue is not null || !titleMatches))
                continue;

            included.AddRange(matching);
            rows.Add(new ReportRow
            {
                Id = bookId,
                Name = title,
                Details = $"{category} · ISBN {isbn}",
                Status = string.Join(" · ", Enum.GetValues<CopyStatus>().Select(status =>
                    $"{matching.Count(item => item == status)} {ReportCatalog.GetCopyStatusLabel(status)}")),
                PrimaryValue = matching.Length,
                SecondaryValue = matching.Count(status => status == CopyStatus.Available)
            });
        }

        return CreateResult(
            query,
            "Collection Inventory",
            "Current physical-copy counts grouped by catalog title. This is a snapshot, not a date-range report.",
            "BOOK TITLE",
            "CATEGORY / ISBN",
            "SNAPSHOT",
            "COPY STATUS MIX",
            "COPIES",
            "AVAILABLE",
            [
                new("Copies", included.Count),
                new("Available", included.Count(status => status == CopyStatus.Available)),
                new("On Loan", included.Count(status => status == CopyStatus.OnLoan)),
                new("Reserved", included.Count(status => status == CopyStatus.Reserved)),
                new("Under Repair", included.Count(status => status == CopyStatus.UnderRepair)),
                new("Withdrawn", included.Count(status => status == CopyStatus.Withdrawn))
            ],
            rows);
    }

    // ---------- Reservations ----------

    private async Task<ReportResult> GetReservationReportAsync(
        ReportQuery query,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var filter = new FilterBuilder("id,book_id,requested_at,pickup_deadline,status,books(id,title,isbn)");
        filter.AddDateRange("requested_at", query);
        var nowValue = FormatTimestamp(now);
        switch (query.FilterValue)
        {
            case nameof(ReservationStatus.Pending):
                filter.Equal("status", "eq.pending");
                break;
            case nameof(ReservationStatus.ReadyForPickup):
                filter.Equal("status", "eq.ready_for_pickup");
                filter.Equal("pickup_deadline", $"gt.{nowValue}");
                break;
            case nameof(ReservationStatus.Expired):
                filter.Logic($"or(status.eq.expired,and(status.eq.ready_for_pickup,pickup_deadline.lte.{QuoteFilterValue(nowValue)}))");
                break;
            case nameof(ReservationStatus.Completed):
                filter.Equal("status", "eq.completed");
                break;
            case nameof(ReservationStatus.Cancelled):
                filter.Equal("status", "eq.cancelled");
                break;
        }

        IReadOnlyList<ReservationReportRow> reservations = [];
        if (await AddSearchAsync(filter, query.SearchText, SearchTargets.Members | SearchTargets.Books | SearchTargets.Copies, cancellationToken))
            reservations = await FetchBoundedAsync<ReservationReportRow>("reservations", filter, cancellationToken);

        var items = reservations.Select(row =>
        {
            var book = row.Book ?? throw InvalidData("Supabase did not return the reserved catalog book.");
            var status = row.Status switch
            {
                "pending" => ReservationStatus.Pending,
                "ready_for_pickup" when row.PickupDeadline <= now => ReservationStatus.Expired,
                "ready_for_pickup" => ReservationStatus.ReadyForPickup,
                "completed" => ReservationStatus.Completed,
                "expired" => ReservationStatus.Expired,
                "cancelled" => ReservationStatus.Cancelled,
                _ => throw InvalidData("Supabase returned an unsupported reservation status.")
            };
            return (
                BookId: ParseId(book.Id, "book"),
                Title: RequireText(book.Title, "book title"),
                Isbn: RequireText(book.Isbn, "ISBN"),
                row.RequestedAt,
                Status: status);
        }).ToArray();

        var rows = items
            .GroupBy(item => item.BookId)
            .Select(group =>
            {
                var latest = group.MaxBy(item => item.RequestedAt);
                int Count(ReservationStatus status) => group.Count(item => item.Status == status);
                return new ReportRow
                {
                    Id = group.Key,
                    Name = latest.Title,
                    Details = $"ISBN {latest.Isbn}",
                    ActivityDate = latest.RequestedAt.ToLocalTime(),
                    Status = $"{Count(ReservationStatus.Pending)} pending · {Count(ReservationStatus.ReadyForPickup)} ready · " +
                             $"{Count(ReservationStatus.Completed)} completed · {Count(ReservationStatus.Expired)} expired · " +
                             $"{Count(ReservationStatus.Cancelled)} cancelled",
                    PrimaryValue = group.Count(),
                    SecondaryValue = Count(ReservationStatus.Pending) + Count(ReservationStatus.ReadyForPickup)
                };
            });

        return CreateResult(
            query,
            "Reservation Activity",
            "Reservation counts grouped by title and request date.",
            "BOOK TITLE",
            "ISBN",
            "LATEST REQUEST",
            "RESERVATION STATUS MIX",
            "RESERVATIONS",
            "ACTIVE QUEUE",
            [
                new("Reservations", items.Length),
                new("Pending", items.Count(item => item.Status == ReservationStatus.Pending)),
                new("Ready for Pickup", items.Count(item => item.Status == ReservationStatus.ReadyForPickup)),
                new("Completed", items.Count(item => item.Status == ReservationStatus.Completed)),
                new("Expired", items.Count(item => item.Status == ReservationStatus.Expired)),
                new("Cancelled", items.Count(item => item.Status == ReservationStatus.Cancelled))
            ],
            rows);
    }

    // ---------- Sanctions ----------

    private async Task<ReportResult> GetSanctionReportAsync(
        ReportQuery query,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var filter = new FilterBuilder(
            "id,start_date,end_date,reason,status,profiles(full_name,email),loans(copies(inventory_code,books(title)))");
        filter.AddDateRange("start_date", query);
        var nowValue = FormatTimestamp(now);
        switch (query.FilterValue)
        {
            case nameof(SanctionStatus.Active):
                filter.Equal("status", "eq.active");
                filter.Equal("end_date", $"gt.{nowValue}");
                break;
            case nameof(SanctionStatus.Expired):
                filter.Logic($"or(status.eq.expired,and(status.eq.active,end_date.lte.{QuoteFilterValue(nowValue)}))");
                break;
            case nameof(SanctionStatus.Cancelled):
                filter.Equal("status", "eq.cancelled");
                break;
        }

        IReadOnlyList<SanctionReportRow> sanctions = [];
        if (await AddSearchAsync(filter, query.SearchText, SearchTargets.Members | SearchTargets.LoansViaCopies | SearchTargets.Reason, cancellationToken))
            sanctions = await FetchBoundedAsync<SanctionReportRow>("sanctions", filter, cancellationToken);

        var items = sanctions.Select(row =>
        {
            var status = row.Status switch
            {
                "active" when row.EndDate <= now => SanctionStatus.Expired,
                "active" => SanctionStatus.Active,
                "expired" => SanctionStatus.Expired,
                "cancelled" => SanctionStatus.Cancelled,
                _ => throw InvalidData("Supabase returned an unsupported sanction status.")
            };
            var copy = row.Loan?.Copy ?? throw InvalidData("Supabase did not return the sanction's source loan.");
            return (Row: row, Status: status, Copy: copy);
        }).ToArray();

        var rows = items.Select(item => new ReportRow
        {
            Id = ParseId(item.Row.Id, "sanction"),
            Name = RequireText(item.Row.Member?.FullName, "member name"),
            Details = $"{RequireText(item.Row.Reason, "sanction reason")} · " +
                      $"{RequireText(item.Copy.Book?.Title, "book title")} · " +
                      $"{RequireText(item.Copy.InventoryCode, "inventory code")}",
            ActivityDate = item.Row.StartDate.ToLocalTime(),
            Status = item.Status switch
            {
                SanctionStatus.Active => "Active",
                SanctionStatus.Expired => "Expired",
                _ => "Cancelled"
            },
            PrimaryValue = 1,
            SecondaryValue = (int)Math.Ceiling((item.Row.EndDate - item.Row.StartDate).TotalDays)
        });

        return CreateResult(
            query,
            "Sanction History",
            "Sanctions generated by late returns, grouped by source record and start date.",
            "MEMBER",
            "REASON / BOOK / COPY",
            "START DATE",
            "SANCTION STATUS",
            "RECORDS",
            "PENALTY DAYS",
            [
                new("Sanctions", items.Length),
                new("Active", items.Count(item => item.Status == SanctionStatus.Active)),
                new("Expired", items.Count(item => item.Status == SanctionStatus.Expired)),
                new("Cancelled", items.Count(item => item.Status == SanctionStatus.Cancelled))
            ],
            rows);
    }

    // ---------- Members ----------

    private async Task<ReportResult> GetMemberReportAsync(
        ReportQuery query,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var filter = new FilterBuilder(ProfileColumns);
        filter.AddDateRange("created_at", query);
        if (query.FilterValue is not null)
        {
            var separator = query.FilterValue.IndexOf(':');
            var value = query.FilterValue[(separator + 1)..];
            switch (query.FilterValue[..separator])
            {
                case "status":
                    filter.Equal("status", $"eq.{Enum.Parse<ProfileStatus>(value).ToString().ToLowerInvariant()}");
                    break;
                case "role":
                    filter.Equal("role", $"eq.{Enum.Parse<ProfileRole>(value).ToString().ToLowerInvariant()}");
                    break;
                default:
                    throw new ArgumentException("Select a valid member report filter.");
            }
        }

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var pattern = ContainsPattern(query.SearchText);
            filter.Logic($"or(full_name.ilike.{pattern},email.ilike.{pattern})");
        }

        var members = (await FetchBoundedAsync<ProfileRow>("profiles", filter, cancellationToken))
            .Select(MapProfile)
            .ToArray();

        // Loan counts per member: restrict to the listed members when the list is short enough for a URL filter.
        var loanFilter = new FilterBuilder("id,user_id,status");
        if (members.Length <= SearchMatchLimit)
        {
            if (members.Length > 0)
                loanFilter.Equal("user_id", InList(members.Select(member => member.Id)));
        }

        IReadOnlyList<MemberLoanRow> loans = members.Length == 0
            ? []
            : await FetchBoundedAsync<MemberLoanRow>("loans", loanFilter, cancellationToken);
        var loansByMember = loans
            .GroupBy(row => ParseId(row.UserId, "loan member"))
            .ToDictionary(
                group => group.Key,
                group => (Total: group.Count(), Outstanding: group.Count(row => row.Status is "active" or "overdue")));

        var rows = members.Select(member =>
        {
            loansByMember.TryGetValue(member.Id, out var counts);
            return new ReportRow
            {
                Id = member.Id,
                Name = member.FullName,
                Details = $"{member.RoleLabel} · {member.EmailDisplay}",
                ActivityDate = new DateTimeOffset(member.CreatedAt),
                Status = member.StatusLabel,
                PrimaryValue = counts.Total,
                SecondaryValue = counts.Outstanding
            };
        });

        return CreateResult(
            query,
            "Member Accounts",
            "Account status and recorded loan counts by member. Date filters use the profile creation date.",
            "MEMBER",
            "ROLE / EMAIL",
            "MEMBER SINCE",
            "ACCOUNT STATUS",
            "LOANS",
            "OUTSTANDING",
            [
                new("Members", members.Length),
                new("Active", members.Count(member => member.Status == ProfileStatus.Active)),
                new("Sanctioned", members.Count(member => member.Status == ProfileStatus.Sanctioned)),
                new("Deregistered", members.Count(member => member.Status == ProfileStatus.Deregistered))
            ],
            rows);
    }

    // ---------- Shared helpers ----------

    [Flags]
    private enum SearchTargets
    {
        Members = 1,
        Books = 2,
        Copies = 4,
        BooksViaCopies = 8,
        LoansViaCopies = 16,
        Reason = 32
    }

    /// <summary>
    /// Resolves the search text into ID filters on the report's source table.
    /// Returns false when nothing can match, so the caller can skip the source query.
    /// </summary>
    private async Task<bool> AddSearchAsync(
        FilterBuilder filter,
        string searchText,
        SearchTargets targets,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(searchText))
            return true;

        var pattern = ContainsPattern(searchText);
        var conditions = new List<string>();
        if (targets.HasFlag(SearchTargets.Reason))
            conditions.Add($"reason.ilike.{pattern}");

        var membersTask = targets.HasFlag(SearchTargets.Members)
            ? FindIdsAsync("profiles", $"(full_name.ilike.{pattern},email.ilike.{pattern})", null, cancellationToken)
            : Task.FromResult<IReadOnlyList<Guid>>([]);
        var needsBooks = targets.HasFlag(SearchTargets.Books) || targets.HasFlag(SearchTargets.BooksViaCopies) ||
                         targets.HasFlag(SearchTargets.LoansViaCopies);
        var booksTask = needsBooks
            ? FindIdsAsync("books", $"(title.ilike.{pattern},isbn.ilike.{pattern})", null, cancellationToken)
            : Task.FromResult<IReadOnlyList<Guid>>([]);
        var needsCopies = targets.HasFlag(SearchTargets.Copies) || targets.HasFlag(SearchTargets.LoansViaCopies);
        var copiesTask = needsCopies
            ? FindIdsAsync("copies", null, ("inventory_code", $"ilike.{pattern}"), cancellationToken)
            : Task.FromResult<IReadOnlyList<Guid>>([]);
        await Task.WhenAll(membersTask, booksTask, copiesTask);

        if (membersTask.Result.Count > 0)
            conditions.Add($"user_id.{InList(membersTask.Result)}");
        if (targets.HasFlag(SearchTargets.Books) && booksTask.Result.Count > 0)
            conditions.Add($"book_id.{InList(booksTask.Result)}");

        var copyIds = copiesTask.Result.ToHashSet();
        if ((targets.HasFlag(SearchTargets.BooksViaCopies) || targets.HasFlag(SearchTargets.LoansViaCopies)) &&
            booksTask.Result.Count > 0)
        {
            copyIds.UnionWith(await FindIdsAsync(
                "copies",
                null,
                ("book_id", InList(booksTask.Result)),
                cancellationToken,
                SearchMatchLimit * 2));
        }

        if (targets.HasFlag(SearchTargets.Copies) || targets.HasFlag(SearchTargets.BooksViaCopies))
        {
            if (copyIds.Count > 0)
                conditions.Add($"copy_id.{InList(copyIds)}");
        }
        else if (targets.HasFlag(SearchTargets.LoansViaCopies) && copyIds.Count > 0)
        {
            var loanIds = await FindIdsAsync("loans", null, ("copy_id", InList(copyIds)), cancellationToken, SearchMatchLimit * 2);
            if (loanIds.Count > 0)
                conditions.Add($"loan_id.{InList(loanIds)}");
        }

        if (conditions.Count == 0)
            return false;

        filter.Logic($"or({string.Join(",", conditions)})");
        return true;
    }

    private async Task<IReadOnlyList<Guid>> FindIdsAsync(
        string resource,
        string? orFilter,
        (string Key, string Value)? columnFilter,
        CancellationToken cancellationToken,
        int limit = SearchMatchLimit)
    {
        var parameters = new Dictionary<string, string>
        {
            ["select"] = "id",
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture)
        };
        if (orFilter is not null)
            parameters["or"] = orFilter;
        if (columnFilter is { } column)
            parameters[column.Key] = column.Value;

        var rows = await _dataClient.GetRowsAsync<IdRow>(resource, parameters, cancellationToken);
        return rows.Select(row => ParseId(row.Id, resource)).ToArray();
    }

    /// <summary>
    /// Reads every row of a filtered source in pages of 1,000, refusing sources larger than
    /// <see cref="MaximumReportRecords"/> before downloading them.
    /// </summary>
    private async Task<IReadOnlyList<T>> FetchBoundedAsync<T>(
        string resource,
        FilterBuilder filter,
        CancellationToken cancellationToken)
    {
        var parameters = filter.Build();
        var rows = new List<T>();
        for (var page = 1; ; page++)
        {
            var result = await _dataClient.GetPageAsync<T>(resource, parameters, page, RestPageSize, cancellationToken);
            if (result.TotalCount > MaximumReportRecords)
                throw new InvalidOperationException(TooManyRecordsMessage);

            rows.AddRange(result.Items);
            if (result.Page < page || page * RestPageSize >= result.TotalCount)
                return rows;
        }
    }

    private static ReportResult CreateResult(
        ReportQuery query,
        string title,
        string description,
        string nameColumnHeader,
        string detailsColumnHeader,
        string dateColumnHeader,
        string statusColumnHeader,
        string primaryValueColumnHeader,
        string secondaryValueColumnHeader,
        IReadOnlyList<ReportMetric> metrics,
        IEnumerable<ReportRow> rows)
    {
        var ordered = ApplySorting(rows, query.SortField, query.SortDescending).ToList();
        var totalPages = Math.Max(1, (int)Math.Ceiling(ordered.Count / (double)query.PageSize));
        var page = Math.Min(query.Page, totalPages);

        return new ReportResult
        {
            Type = query.Type,
            Title = title,
            Description = description,
            SearchPlaceholder = ReportCatalog.GetSearchPlaceholder(query.Type),
            NameColumnHeader = nameColumnHeader,
            DetailsColumnHeader = detailsColumnHeader,
            DateColumnHeader = dateColumnHeader,
            StatusColumnHeader = statusColumnHeader,
            PrimaryValueColumnHeader = primaryValueColumnHeader,
            SecondaryValueColumnHeader = secondaryValueColumnHeader,
            FilterOptions = ReportCatalog.GetFilters(query.Type),
            Metrics = metrics,
            Items = ordered.Skip((page - 1) * query.PageSize).Take(query.PageSize).ToArray(),
            TotalCount = ordered.Count,
            Page = page,
            PageSize = query.PageSize
        };
    }

    private static IOrderedEnumerable<ReportRow> ApplySorting(
        IEnumerable<ReportRow> rows,
        ReportSortField field,
        bool descending)
    {
        IOrderedEnumerable<ReportRow> ordered = (field, descending) switch
        {
            (ReportSortField.Name, false) => rows.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase),
            (ReportSortField.Name, true) => rows.OrderByDescending(item => item.Name, StringComparer.OrdinalIgnoreCase),
            (ReportSortField.ActivityDate, false) => rows.OrderBy(item => item.ActivityDate),
            (ReportSortField.ActivityDate, true) => rows.OrderByDescending(item => item.ActivityDate),
            (ReportSortField.Status, false) => rows.OrderBy(item => item.Status, StringComparer.OrdinalIgnoreCase),
            (ReportSortField.Status, true) => rows.OrderByDescending(item => item.Status, StringComparer.OrdinalIgnoreCase),
            (ReportSortField.PrimaryValue, false) => rows.OrderBy(item => item.PrimaryValue),
            (ReportSortField.PrimaryValue, true) => rows.OrderByDescending(item => item.PrimaryValue),
            (ReportSortField.SecondaryValue, false) => rows.OrderBy(item => item.SecondaryValue),
            (ReportSortField.SecondaryValue, true) => rows.OrderByDescending(item => item.SecondaryValue),
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
        return ordered.ThenBy(item => item.Id);
    }

    private static LoanStatus EffectiveLoanStatus(string? status, DateTimeOffset dueDate, DateTimeOffset now) =>
        status switch
        {
            "active" when dueDate < now => LoanStatus.Overdue,
            "active" => LoanStatus.Active,
            "overdue" => LoanStatus.Overdue,
            "returned" => LoanStatus.Returned,
            _ => throw InvalidData("Supabase returned an unsupported loan status.")
        };

    private static CopyStatus ParseCopyStatus(string? status) => status switch
    {
        "available" => CopyStatus.Available,
        "on_loan" => CopyStatus.OnLoan,
        "reserved" => CopyStatus.Reserved,
        "under_repair" => CopyStatus.UnderRepair,
        "withdrawn" => CopyStatus.Withdrawn,
        _ => throw InvalidData("Supabase returned an unsupported copy status.")
    };

    private static string ToDatabaseCopyStatus(CopyStatus status) => status switch
    {
        CopyStatus.Available => "available",
        CopyStatus.OnLoan => "on_loan",
        CopyStatus.Reserved => "reserved",
        CopyStatus.UnderRepair => "under_repair",
        CopyStatus.Withdrawn => "withdrawn",
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };

    private static bool Contains(string? value, string search) =>
        value?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false;

    private void EnsureStaff()
    {
        var current = _userSessionService.GetCurrentOperator();
        if (current.Status != ProfileStatus.Active || current.RoleLabel is not ("Librarian" or "Admin"))
            throw new UnauthorizedAccessException("Only active library staff can view reports.");
    }

    private static void ValidateQuery(ReportQuery query)
    {
        if (!Enum.IsDefined(query.Type))
            throw new ArgumentOutOfRangeException(nameof(query.Type), "Select a valid report.");
        if (!Enum.IsDefined(query.SortField))
            throw new ArgumentOutOfRangeException(nameof(query.SortField), "Select a valid sort field.");
        if (query.Page < 1)
            throw new ArgumentOutOfRangeException(nameof(query.Page), "Page must be greater than zero.");
        if (query.PageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(query.PageSize), "Page size must be greater than zero.");
        if (query.FromDate.HasValue && query.ThroughDate.HasValue &&
            query.FromDate.Value.Date > query.ThroughDate.Value.Date)
        {
            throw new ArgumentException("The end date must be on or after the start date.");
        }
        if (query.Type == ReportType.Inventory && (query.FromDate.HasValue || query.ThroughDate.HasValue))
            throw new ArgumentException("Date filters are not supported for the current inventory snapshot.");
        if (query.FilterValue is not null &&
            !ReportCatalog.GetFilters(query.Type).Any(option =>
                string.Equals(option.Value, query.FilterValue, StringComparison.Ordinal)))
        {
            throw new ArgumentException("Select a valid report filter.");
        }
    }

    /// <summary>PostgREST parameters with a stable order and AND-combined logical conditions.</summary>
    private sealed class FilterBuilder(string select)
    {
        private readonly Dictionary<string, string> _parameters = new(StringComparer.Ordinal)
        {
            ["select"] = select,
            ["order"] = "id.asc"
        };
        private readonly List<string> _logic = [];

        public void Equal(string column, string condition) => _parameters[column] = condition;

        public void Logic(string condition) => _logic.Add(condition);

        public void AddDateRange(string column, ReportQuery query)
        {
            if (query.FromDate.HasValue)
                Logic($"{column}.gte.{QuoteFilterValue(FormatTimestamp(StartOfLocalDay(query.FromDate.Value)))}");
            if (query.ThroughDate.HasValue)
                Logic($"{column}.lt.{QuoteFilterValue(FormatTimestamp(StartOfLocalDay(query.ThroughDate.Value.Date.AddDays(1))))}");
        }

        public IReadOnlyDictionary<string, string> Build()
        {
            var parameters = new Dictionary<string, string>(_parameters, StringComparer.Ordinal);
            if (_logic.Count > 0)
                parameters["and"] = $"({string.Join(",", _logic)})";
            return parameters;
        }

        private static DateTimeOffset StartOfLocalDay(DateTime date) =>
            new(DateTime.SpecifyKind(date.Date, DateTimeKind.Local));
    }

    // ---------- Row shapes ----------

    private sealed class CirculationRow
    {
        [JsonPropertyName("id")] public string? Id { get; init; }
        [JsonPropertyName("loan_date")] public DateTimeOffset LoanDate { get; init; }
        [JsonPropertyName("due_date")] public DateTimeOffset DueDate { get; init; }
        [JsonPropertyName("status")] public string? Status { get; init; }
        [JsonPropertyName("copies")] public CopyReference? Copy { get; init; }
    }

    private sealed class CopyReference
    {
        [JsonPropertyName("book_id")] public string? BookId { get; init; }
        [JsonPropertyName("inventory_code")] public string? InventoryCode { get; init; }
        [JsonPropertyName("books")] public BookRow? Book { get; init; }
    }

    private sealed class InventoryBookRow
    {
        [JsonPropertyName("id")] public string? Id { get; init; }
        [JsonPropertyName("title")] public string? Title { get; init; }
        [JsonPropertyName("authors")] public string? Authors { get; init; }
        [JsonPropertyName("isbn")] public string? Isbn { get; init; }
        [JsonPropertyName("category")] public CategoryReference? Category { get; init; }
    }

    private sealed class CategoryReference
    {
        [JsonPropertyName("name")] public string? Name { get; init; }
    }

    private sealed class InventoryCopyRow
    {
        [JsonPropertyName("id")] public string? Id { get; init; }
        [JsonPropertyName("book_id")] public string? BookId { get; init; }
        [JsonPropertyName("inventory_code")] public string? InventoryCode { get; init; }
        [JsonPropertyName("location")] public string? Location { get; init; }
        [JsonPropertyName("status")] public string? Status { get; init; }
    }

    private sealed class ReservationReportRow
    {
        [JsonPropertyName("id")] public string? Id { get; init; }
        [JsonPropertyName("book_id")] public string? BookId { get; init; }
        [JsonPropertyName("requested_at")] public DateTimeOffset RequestedAt { get; init; }
        [JsonPropertyName("pickup_deadline")] public DateTimeOffset? PickupDeadline { get; init; }
        [JsonPropertyName("status")] public string? Status { get; init; }
        [JsonPropertyName("books")] public BookRow? Book { get; init; }
    }

    private sealed class SanctionReportRow
    {
        [JsonPropertyName("id")] public string? Id { get; init; }
        [JsonPropertyName("start_date")] public DateTimeOffset StartDate { get; init; }
        [JsonPropertyName("end_date")] public DateTimeOffset EndDate { get; init; }
        [JsonPropertyName("reason")] public string? Reason { get; init; }
        [JsonPropertyName("status")] public string? Status { get; init; }
        [JsonPropertyName("profiles")] public MemberReference? Member { get; init; }
        [JsonPropertyName("loans")] public LoanReference? Loan { get; init; }
    }

    private sealed class MemberReference
    {
        [JsonPropertyName("full_name")] public string? FullName { get; init; }
        [JsonPropertyName("email")] public string? Email { get; init; }
    }

    private sealed class LoanReference
    {
        [JsonPropertyName("copies")] public CopyReference? Copy { get; init; }
    }

    private sealed class MemberLoanRow
    {
        [JsonPropertyName("id")] public string? Id { get; init; }
        [JsonPropertyName("user_id")] public string? UserId { get; init; }
        [JsonPropertyName("status")] public string? Status { get; init; }
    }
}
