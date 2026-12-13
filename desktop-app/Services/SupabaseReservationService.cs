using System.Globalization;
using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using static BiblioFlow.Desktop.Services.SupabaseRecordMapping;

namespace BiblioFlow.Desktop.Services;

/// <summary>
/// Reservations backed by Supabase. Rows are read through PostgREST (RLS: own reservations or staff);
/// cancellations and pickups go through cancel_reservation and pickup_reservation, which own FIFO
/// copy assignment, copy statuses and the 72-hour pickup deadline.
/// create_reservation only reserves for the authenticated member, so staff cannot create
/// reservations on behalf of another member from the desktop application.
/// </summary>
public sealed class SupabaseReservationService : IReservationService
{
    public const string CreationUnsupportedMessage =
        "Reservations can only be created by members from their own account. " +
        "The library database does not allow staff to create reservations on behalf of a member.";

    private const int RestPageSize = 1000;
    private const int SearchMatchLimit = 100;
    private const string ReservationColumns =
        "id,queue_sequence,user_id,book_id,copy_id,requested_at,pickup_deadline,status,created_at,updated_at";
    private const string ReservationSelect =
        ReservationColumns +
        ",profiles(" + ProfileColumns + ")" +
        ",books(id,title,isbn,authors)" +
        ",copy:copies!reservations_copy_id_fkey(" + CopyColumns + ")";

    private static readonly IReadOnlyDictionary<string, Func<Exception>> CancelErrors =
        new Dictionary<string, Func<Exception>>(StringComparer.Ordinal)
        {
            ["Reservation not found"] = () =>
                new KeyNotFoundException("The selected reservation could not be found."),
            ["Only pending or ready reservations can be cancelled"] = () =>
                new InvalidOperationException("Only pending or ready-for-pickup reservations can be cancelled."),
            ["You cannot cancel this reservation"] = () =>
                new UnauthorizedAccessException("You do not have permission to cancel this reservation.")
        };

    private static readonly IReadOnlyDictionary<string, Func<Exception>> PickupErrors =
        new Dictionary<string, Func<Exception>>(StringComparer.Ordinal)
        {
            ["Reservation not found"] = () =>
                new KeyNotFoundException("The selected reservation could not be found."),
            ["Reservation is not available for pickup"] = () =>
                new InvalidOperationException(
                    $"This reservation is not ready for pickup or its {LoanPolicy.ReservationPickupHours}-hour pickup deadline has passed."),
            ["Borrower must have an active profile"] = () =>
                new InvalidOperationException("The member's account is not active, so the reservation cannot be picked up."),
            ["Assigned copy is not reserved"] = () =>
                new InvalidOperationException("The assigned copy is no longer reserved for this reservation.")
        };

    private readonly SupabaseDataRestClient _dataClient;
    private readonly IUserSessionService _userSessionService;
    private readonly TimeProvider _timeProvider;

    public SupabaseReservationService(
        SupabaseDataRestClient dataClient,
        IUserSessionService userSessionService,
        TimeProvider timeProvider)
    {
        _dataClient = dataClient ?? throw new ArgumentNullException(nameof(dataClient));
        _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public bool CanCreateReservations => false;

    public bool CanProcessPickups => IsActiveStaff();

    public async Task<PagedResult<ReservationListItem>> GetReservationsAsync(
        ReservationQuery query,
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
            ["select"] = ReservationSelect,
            ["order"] = $"{GetSortColumn(query.SortField)}.{(query.SortDescending ? "desc" : "asc")}" +
                        (query.SortField == ReservationSortField.QueueSequence ? string.Empty : ",queue_sequence.asc")
        };
        var logic = new List<string>();

        switch (query.Status)
        {
            case ReservationStatus.Pending:
                parameters["status"] = "eq.pending";
                break;
            case ReservationStatus.ReadyForPickup:
                parameters["status"] = "eq.ready_for_pickup";
                parameters["pickup_deadline"] = $"gt.{nowValue}";
                break;
            case ReservationStatus.Expired:
                logic.Add($"or(status.eq.expired,and(status.eq.ready_for_pickup,pickup_deadline.lte.{QuoteFilterValue(nowValue)}))");
                break;
            case ReservationStatus.Completed:
                parameters["status"] = "eq.completed";
                break;
            case ReservationStatus.Cancelled:
                parameters["status"] = "eq.cancelled";
                break;
        }

        if (query.RequestedFrom.HasValue)
            logic.Add($"requested_at.gte.{QuoteFilterValue(FormatTimestamp(StartOfLocalDay(query.RequestedFrom.Value)))}");
        if (query.RequestedThrough.HasValue)
        {
            var exclusiveEnd = StartOfLocalDay(query.RequestedThrough.Value.Date.AddDays(1));
            logic.Add($"requested_at.lt.{QuoteFilterValue(FormatTimestamp(exclusiveEnd))}");
        }

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var matches = await ResolveSearchAsync(query.SearchText, cancellationToken);
            if (matches.Count == 0)
            {
                return new PagedResult<ReservationListItem>
                {
                    Items = [],
                    TotalCount = 0,
                    Page = 1,
                    PageSize = pageSize
                };
            }

            logic.Add($"or({string.Join(",", matches)})");
        }

        if (logic.Count > 0)
            parameters["and"] = $"({string.Join(",", logic)})";

        var page = await _dataClient.GetPageAsync<ReservationRow>(
            "reservations",
            parameters,
            query.Page,
            pageSize,
            cancellationToken);
        var positions = await GetQueuePositionsAsync(page.Items, cancellationToken);

        return new PagedResult<ReservationListItem>
        {
            Items = page.Items.Select(row => MapListItem(row, now, positions)).ToArray(),
            TotalCount = page.TotalCount,
            Page = page.Page,
            PageSize = pageSize
        };
    }

    public async Task<ReservationListItem?> GetReservationByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (id == Guid.Empty)
            return null;

        var rows = await _dataClient.GetRowsAsync<ReservationRow>(
            "reservations",
            new Dictionary<string, string>
            {
                ["select"] = ReservationSelect,
                ["id"] = $"eq.{id:D}"
            },
            cancellationToken);
        if (rows.Count == 0)
            return null;

        var positions = await GetQueuePositionsAsync(rows, cancellationToken);
        return MapListItem(rows[0], _timeProvider.GetUtcNow(), positions);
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
                ["role"] = "eq.member",
                ["status"] = "eq.active",
                ["order"] = "full_name.asc,id.asc"
            },
            cancellationToken);
        return rows.Select(MapProfile).ToArray();
    }

    public async Task<IReadOnlyList<Book>> GetReservableBooksAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        var rows = await GetAllRowsAsync<BookRow>(
            "books",
            new Dictionary<string, string>
            {
                ["select"] = "id,title,isbn,authors",
                ["order"] = "title.asc,id.asc"
            },
            cancellationToken);
        return rows.Select(MapBook).ToArray();
    }

    public Task<Reservation> CreateReservationAsync(
        Guid memberId,
        Guid bookId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(CreationUnsupportedMessage);

    public async Task<Reservation> CancelReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (reservationId == Guid.Empty)
            throw new ArgumentException("Select a valid reservation.", nameof(reservationId));

        // cancel_reservation still accepts a ready reservation whose pickup deadline has passed
        // until the maintenance job expires it; the desktop treats that reservation as expired.
        var current = await GetReservationByIdAsync(reservationId, cancellationToken)
                      ?? throw new KeyNotFoundException("The selected reservation could not be found.");
        if (!current.Reservation.CanBeCancelled(_timeProvider.GetUtcNow()))
            throw new InvalidOperationException("Only pending or ready-for-pickup reservations can be cancelled.");

        var row = await InvokeReservationRpcAsync(
            "cancel_reservation",
            reservationId,
            CancelErrors,
            cancellationToken);
        return MapReservation(row, _timeProvider.GetUtcNow());
    }

    public async Task<Reservation> PickupReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (reservationId == Guid.Empty)
            throw new ArgumentException("Select a valid reservation.", nameof(reservationId));

        var current = await GetReservationByIdAsync(reservationId, cancellationToken)
                      ?? throw new KeyNotFoundException("The selected reservation could not be found.");
        if (!current.Reservation.CanBePickedUp(_timeProvider.GetUtcNow()))
        {
            throw new InvalidOperationException(
                $"This reservation is not ready for pickup or its {LoanPolicy.ReservationPickupHours}-hour pickup deadline has passed.");
        }

        var row = await InvokeReservationRpcAsync(
            "pickup_reservation",
            reservationId,
            PickupErrors,
            cancellationToken);
        return MapReservation(row, _timeProvider.GetUtcNow());
    }

    // The database dispatches pending reservations inside create_reservation, cancel_reservation,
    // return_loan and the daily maintenance job; the dispatch function itself is not callable by clients.
    public Task DispatchPendingReservationsAsync(
        Guid bookId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            "Reservation queues are processed automatically by the library database.");

    public async Task<bool> HasOutstandingReservationsAsync(
        Guid bookId,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (bookId == Guid.Empty)
            throw new ArgumentException("A valid book is required.", nameof(bookId));

        var page = await _dataClient.GetPageAsync<IdRow>(
            "reservations",
            new Dictionary<string, string>
            {
                ["select"] = "id",
                ["book_id"] = $"eq.{bookId:D}",
                ["status"] = "in.(pending,ready_for_pickup)"
            },
            1,
            1,
            cancellationToken);
        return page.TotalCount > 0;
    }

    private async Task<ReservationRow> InvokeReservationRpcAsync(
        string functionName,
        Guid reservationId,
        IReadOnlyDictionary<string, Func<Exception>> knownErrors,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _dataClient.InvokeRpcAsync<ReservationRow>(
                functionName,
                new ReservationIdPayload(reservationId),
                cancellationToken);
        }
        catch (SupabaseDataException exception)
        {
            throw MapRpcError(
                exception,
                "Only active librarians or administrators can manage reservations.",
                knownErrors);
        }
    }

    private async Task<IReadOnlyDictionary<Guid, int>> GetQueuePositionsAsync(
        IReadOnlyList<ReservationRow> rows,
        CancellationToken cancellationToken)
    {
        var pendingBookIds = rows
            .Where(row => row.Status == "pending")
            .Select(row => ParseId(row.BookId, "reservation book"))
            .Distinct()
            .ToArray();
        if (pendingBookIds.Length == 0)
            return new Dictionary<Guid, int>();

        // FIFO order used by dispatch_next_reservation: requested_at, then queue_sequence.
        var queue = await GetAllRowsAsync<QueueRow>(
            "reservations",
            new Dictionary<string, string>
            {
                ["select"] = "id,book_id",
                ["status"] = "eq.pending",
                ["book_id"] = InList(pendingBookIds),
                ["order"] = "requested_at.asc,queue_sequence.asc"
            },
            cancellationToken);

        return queue
            .GroupBy(row => ParseId(row.BookId, "reservation book"))
            .SelectMany(group => group.Select((row, index) => (Id: ParseId(row.Id, "reservation"), Position: index + 1)))
            .ToDictionary(item => item.Id, item => item.Position);
    }

    private async Task<IReadOnlyList<string>> ResolveSearchAsync(
        string searchText,
        CancellationToken cancellationToken)
    {
        var pattern = ContainsPattern(searchText);
        var limit = SearchMatchLimit.ToString(CultureInfo.InvariantCulture);
        var membersTask = _dataClient.GetRowsAsync<IdRow>(
            "profiles",
            new Dictionary<string, string>
            {
                ["select"] = "id",
                ["or"] = $"(full_name.ilike.{pattern},email.ilike.{pattern})",
                ["limit"] = limit
            },
            cancellationToken);
        var booksTask = _dataClient.GetRowsAsync<IdRow>(
            "books",
            new Dictionary<string, string>
            {
                ["select"] = "id",
                ["or"] = $"(title.ilike.{pattern},isbn.ilike.{pattern})",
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
        await Task.WhenAll(membersTask, booksTask, copiesTask);

        var matches = new List<string>();
        AddMatch(matches, "user_id", membersTask.Result, "profile");
        AddMatch(matches, "book_id", booksTask.Result, "book");
        AddMatch(matches, "copy_id", copiesTask.Result, "copy");
        return matches;
    }

    private static void AddMatch(List<string> matches, string column, IReadOnlyList<IdRow> rows, string recordName)
    {
        if (rows.Count > 0)
            matches.Add($"{column}.{InList(rows.Select(row => ParseId(row.Id, recordName)))}");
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

    private bool IsActiveStaff()
    {
        var current = _userSessionService.GetCurrentOperator();
        return current.Status == ProfileStatus.Active && current.RoleLabel is "Librarian" or "Admin";
    }

    private void EnsureStaff()
    {
        if (!IsActiveStaff())
            throw new UnauthorizedAccessException("Only active librarians or administrators can manage reservations.");
    }

    private static DateTimeOffset StartOfLocalDay(DateTime date) =>
        new(DateTime.SpecifyKind(date.Date, DateTimeKind.Local));

    private static ReservationListItem MapListItem(
        ReservationRow row,
        DateTimeOffset now,
        IReadOnlyDictionary<Guid, int> positions)
    {
        var reservation = MapReservation(row, now);
        var book = row.Book ?? throw InvalidData("Supabase did not return the reserved catalog book.");
        return new ReservationListItem(
            reservation,
            MapProfile(row.Member),
            MapBook(book),
            row.Copy is null ? null : MapCopy(row.Copy, book),
            reservation.Status == ReservationStatus.Pending && positions.TryGetValue(reservation.Id, out var position)
                ? position
                : null);
    }

    private static Reservation MapReservation(ReservationRow row, DateTimeOffset now)
    {
        var status = row.Status switch
        {
            "pending" => ReservationStatus.Pending,
            "ready_for_pickup" => ReservationStatus.ReadyForPickup,
            "completed" => ReservationStatus.Completed,
            "expired" => ReservationStatus.Expired,
            "cancelled" => ReservationStatus.Cancelled,
            _ => throw InvalidData("Supabase returned an unsupported reservation status.")
        };

        // The maintenance job expires reservations whose pickup deadline passed; pickup_reservation
        // already rejects them, so present them as expired until the job runs.
        if (status == ReservationStatus.ReadyForPickup && row.PickupDeadline <= now)
            status = ReservationStatus.Expired;

        return new Reservation
        {
            Id = ParseId(row.Id, "reservation"),
            QueueSequence = row.QueueSequence,
            MemberId = ParseId(row.UserId, "reservation member"),
            BookId = ParseId(row.BookId, "reservation book"),
            CopyId = row.CopyId is null ? null : ParseId(row.CopyId, "reservation copy"),
            RequestedAt = row.RequestedAt,
            PickupDeadline = row.PickupDeadline,
            Status = status,
            CreatedAt = row.CreatedAt,
            UpdatedAt = row.UpdatedAt
        };
    }

    private static string GetSortColumn(ReservationSortField field) => field switch
    {
        ReservationSortField.PickupDeadline => "pickup_deadline",
        ReservationSortField.Member => "profiles(full_name)",
        ReservationSortField.BookTitle => "books(title)",
        ReservationSortField.Status => "status",
        ReservationSortField.QueueSequence => "queue_sequence",
        _ => "requested_at"
    };

    private static void ValidateQuery(ReservationQuery query)
    {
        if (query.Page < 1)
            throw new ArgumentOutOfRangeException(nameof(query.Page), "Page must be greater than zero.");
        if (query.PageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(query.PageSize), "Page size must be greater than zero.");
        if (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
            throw new ArgumentOutOfRangeException(nameof(query.Status), "Select a valid reservation status.");
        if (!Enum.IsDefined(query.SortField))
            throw new ArgumentOutOfRangeException(nameof(query.SortField), "Select a valid sort field.");
        if (query.RequestedFrom.HasValue && query.RequestedThrough.HasValue &&
            query.RequestedThrough.Value.Date < query.RequestedFrom.Value.Date)
        {
            throw new ArgumentException("The end date must be on or after the start date.");
        }
    }

    private sealed record ReservationIdPayload(
        [property: JsonPropertyName("p_reservation_id")] Guid ReservationId);

    private sealed class QueueRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("book_id")]
        public string? BookId { get; init; }
    }

    private sealed class ReservationRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("queue_sequence")]
        public long QueueSequence { get; init; }

        [JsonPropertyName("user_id")]
        public string? UserId { get; init; }

        [JsonPropertyName("book_id")]
        public string? BookId { get; init; }

        [JsonPropertyName("copy_id")]
        public string? CopyId { get; init; }

        [JsonPropertyName("requested_at")]
        public DateTimeOffset RequestedAt { get; init; }

        [JsonPropertyName("pickup_deadline")]
        public DateTimeOffset? PickupDeadline { get; init; }

        [JsonPropertyName("status")]
        public string? Status { get; init; }

        [JsonPropertyName("created_at")]
        public DateTimeOffset CreatedAt { get; init; }

        [JsonPropertyName("updated_at")]
        public DateTimeOffset UpdatedAt { get; init; }

        [JsonPropertyName("profiles")]
        public ProfileRow? Member { get; init; }

        [JsonPropertyName("books")]
        public BookRow? Book { get; init; }

        [JsonPropertyName("copy")]
        public CopyRow? Copy { get; init; }
    }
}
