using System.IO;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services.Mock;

public sealed class MockReservationService(
    IBookService bookService,
    ICopyService copyService,
    IMemberService memberService,
    IUserSessionService userSessionService,
    TimeProvider timeProvider) : IReservationService
{
    private readonly SemaphoreSlim _initializationGate = new(1, 1);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly List<Reservation> _reservations = [];
    private long _nextQueueSequence;
    private bool _initialized;

    public bool CanCreateReservations => true;

    // Pickups create loans, which the in-memory services cannot do atomically.
    public bool CanProcessPickups => false;

    public Task<Reservation> PickupReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Reservation pickups require the Supabase backend.");

    public async Task<PagedResult<ReservationListItem>> GetReservationsAsync(
        ReservationQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateQuery(query);
        EnsureCanViewReservations();
        await EnsureInitializedAsync(cancellationToken);
        await ProcessExpirationsAndDispatchAsync(cancellationToken);

        var (members, books, copies) = await GetRelatedRecordsAsync(cancellationToken);
        var memberById = members.ToDictionary(member => member.Id);
        var bookById = books.ToDictionary(book => book.Id);
        var copyById = copies.ToDictionary(copy => copy.Id);

        Reservation[] reservations;
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            reservations = _reservations.Select(item => item.Clone()).ToArray();
        }
        finally
        {
            _writeGate.Release();
        }

        var queuePositions = reservations
            .Where(item => item.Status == ReservationStatus.Pending)
            .GroupBy(item => item.BookId)
            .SelectMany(group => group
                .OrderBy(item => item.RequestedAt)
                .ThenBy(item => item.QueueSequence)
                .Select((item, index) => new { item.Id, Position = index + 1 }))
            .ToDictionary(item => item.Id, item => item.Position);

        IEnumerable<ReservationListItem> items = reservations.Select(reservation =>
        {
            if (!memberById.TryGetValue(reservation.MemberId, out var member))
                throw new InvalidDataException($"Reservation {reservation.Id} references a missing member.");
            if (!bookById.TryGetValue(reservation.BookId, out var book))
                throw new InvalidDataException($"Reservation {reservation.Id} references a missing book.");

            BookCopy? copy = null;
            if (reservation.CopyId.HasValue &&
                !copyById.TryGetValue(reservation.CopyId.Value, out copy))
            {
                throw new InvalidDataException($"Reservation {reservation.Id} references a missing physical copy.");
            }

            queuePositions.TryGetValue(reservation.Id, out var queuePosition);
            return new ReservationListItem(
                reservation,
                member,
                book,
                copy,
                queuePositions.ContainsKey(reservation.Id) ? queuePosition : null);
        });

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var search = query.SearchText.Trim();
            items = items.Where(item =>
                item.MemberName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.MemberEmail.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.BookTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.BookIsbn.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.InventoryCode.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        if (query.Status.HasValue)
            items = items.Where(item => item.Status == query.Status.Value);
        if (query.RequestedFrom.HasValue)
            items = items.Where(item => item.RequestedAt.Date >= query.RequestedFrom.Value.Date);
        if (query.RequestedThrough.HasValue)
            items = items.Where(item => item.RequestedAt.Date <= query.RequestedThrough.Value.Date);

        var ordered = ApplySorting(items, query.SortField, query.SortDescending).ToList();
        var totalCount = ordered.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)query.PageSize));
        var page = Math.Min(query.Page, totalPages);
        cancellationToken.ThrowIfCancellationRequested();

        return new PagedResult<ReservationListItem>
        {
            Items = ordered.Skip((page - 1) * query.PageSize).Take(query.PageSize).ToArray(),
            TotalCount = totalCount,
            Page = page,
            PageSize = query.PageSize
        };
    }

    public async Task<ReservationListItem?> GetReservationByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await GetReservationsAsync(new ReservationQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);
        return result.Items.FirstOrDefault(item => item.Id == id);
    }

    public async Task<IReadOnlyList<MemberProfile>> GetEligibleMembersAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewReservations();
        var result = await memberService.GetMembersAsync(new MemberQuery
        {
            Page = 1,
            PageSize = int.MaxValue,
            SortField = MemberSortField.FullName
        }, cancellationToken);

        return result.Items
            .Where(member => member.Role == ProfileRole.Member &&
                             member.Status == ProfileStatus.Active)
            .ToArray();
    }

    public async Task<IReadOnlyList<Book>> GetReservableBooksAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewReservations();
        var result = await bookService.GetBooksAsync(new BookQuery
        {
            Page = 1,
            PageSize = int.MaxValue,
            SortField = BookSortField.Title
        }, cancellationToken);
        return result.Items;
    }

    public async Task<Reservation> CreateReservationAsync(
        Guid memberId,
        Guid bookId,
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewReservations();
        if (memberId == Guid.Empty)
            throw new ArgumentException("Select an active member account.", nameof(memberId));
        if (bookId == Guid.Empty)
            throw new ArgumentException("Select a book to reserve.", nameof(bookId));

        await EnsureInitializedAsync(cancellationToken);
        await ProcessExpirationsAndDispatchAsync(cancellationToken);
        var member = await memberService.GetMemberByIdAsync(memberId, cancellationToken)
            ?? throw new KeyNotFoundException("The selected member could not be found.");
        if (member.Role != ProfileRole.Member || member.Status != ProfileStatus.Active)
            throw new InvalidOperationException("Only active members can create reservations.");
        var book = await bookService.GetBookByIdAsync(bookId, cancellationToken)
            ?? throw new KeyNotFoundException("The selected book could not be found.");

        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            if (_reservations.Any(item =>
                    item.MemberId == memberId &&
                    item.BookId == bookId &&
                    item.Status is ReservationStatus.Pending or ReservationStatus.ReadyForPickup))
            {
                throw new InvalidOperationException(
                    "This member already has an active reservation for this book.");
            }

            var now = timeProvider.GetUtcNow();
            var reservation = new Reservation
            {
                Id = Guid.NewGuid(),
                QueueSequence = Interlocked.Increment(ref _nextQueueSequence),
                MemberId = member.Id,
                BookId = book.Id,
                RequestedAt = now,
                Status = ReservationStatus.Pending,
                CreatedAt = now,
                UpdatedAt = now
            };
            _reservations.Add(reservation);
            await DispatchPendingReservationsForBookAsync(bookId, cancellationToken);
            return reservation.Clone();
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<Reservation> CancelReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewReservations();
        if (reservationId == Guid.Empty)
            throw new ArgumentException("Select a valid reservation.", nameof(reservationId));

        await EnsureInitializedAsync(cancellationToken);
        await ProcessExpirationsAndDispatchAsync(cancellationToken);
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            var reservation = _reservations.FirstOrDefault(item => item.Id == reservationId)
                ?? throw new KeyNotFoundException("The selected reservation could not be found.");
            if (reservation.Status is not (ReservationStatus.Pending or ReservationStatus.ReadyForPickup))
                throw new InvalidOperationException(
                    "Only pending or ready-for-pickup reservations can be cancelled.");

            var copyId = reservation.CopyId;
            if (copyId.HasValue)
            {
                var copy = await copyService.GetCopyByIdAsync(copyId.Value, cancellationToken)
                    ?? throw new KeyNotFoundException("The assigned physical copy could not be found.");
                if (copy.Status != CopyStatus.Reserved)
                    throw new InvalidOperationException(
                        "The assigned copy is no longer reserved for this reservation.");
                await copyService.ReleaseReservedCopyAsync(copy.Id, cancellationToken);
            }

            var now = timeProvider.GetUtcNow();
            reservation.Status = ReservationStatus.Cancelled;
            reservation.UpdatedAt = now;
            await DispatchPendingReservationsForBookAsync(reservation.BookId, cancellationToken);
            return reservation.Clone();
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task DispatchPendingReservationsAsync(
        Guid bookId,
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewReservations();
        if (bookId == Guid.Empty)
            throw new ArgumentException("A valid book is required.", nameof(bookId));
        await EnsureInitializedAsync(cancellationToken);
        await ProcessExpirationsAndDispatchAsync(cancellationToken);

        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            await DispatchPendingReservationsForBookAsync(bookId, cancellationToken);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<bool> HasOutstandingReservationsAsync(
        Guid bookId,
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewReservations();
        if (bookId == Guid.Empty)
            throw new ArgumentException("A valid book is required.", nameof(bookId));
        await EnsureInitializedAsync(cancellationToken);
        await ProcessExpirationsAndDispatchAsync(cancellationToken);

        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            return _reservations.Any(item =>
                item.BookId == bookId &&
                item.Status is ReservationStatus.Pending or ReservationStatus.ReadyForPickup);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task ProcessExpirationsAndDispatchAsync(CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            var now = timeProvider.GetUtcNow();
            var expired = _reservations
                .Where(item => item.Status == ReservationStatus.ReadyForPickup &&
                               item.PickupDeadline <= now)
                .ToArray();
            var affectedBooks = new HashSet<Guid>();

            foreach (var reservation in expired)
            {
                if (reservation.CopyId.HasValue)
                {
                    var copy = await copyService.GetCopyByIdAsync(
                        reservation.CopyId.Value,
                        cancellationToken);
                    if (copy is not null && copy.Status == CopyStatus.Reserved)
                    {
                        await copyService.ReleaseReservedCopyAsync(copy.Id, cancellationToken);
                    }

                }

                reservation.Status = ReservationStatus.Expired;
                reservation.UpdatedAt = now;
                affectedBooks.Add(reservation.BookId);
            }

            foreach (var bookId in _reservations
                         .Where(item => item.Status == ReservationStatus.Pending)
                         .Select(item => item.BookId)
                         .Distinct()
                         .Concat(affectedBooks)
                         .Distinct())
            {
                await DispatchPendingReservationsForBookAsync(bookId, cancellationToken);
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _initialized))
            return;

        await _initializationGate.WaitAsync(cancellationToken);
        try
        {
            if (Volatile.Read(ref _initialized))
                return;

            var (members, books, copies) = await GetRelatedRecordsAsync(cancellationToken);
            var eligibleMembers = members
                .Where(member => member.Role == ProfileRole.Member &&
                                 member.Status == ProfileStatus.Active)
                .OrderBy(member => member.FullName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var bookIds = books.Select(book => book.Id).ToHashSet();
            var reservedCopies = copies
                .Where(copy => copy.Status == CopyStatus.Reserved)
                .OrderBy(copy => copy.InventoryCode, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (reservedCopies.Length > 0 && eligibleMembers.Length == 0)
                throw new InvalidDataException("Reserved mock copies require at least one active member account.");

            var now = timeProvider.GetUtcNow();
            var memberIndex = 0;
            foreach (var copy in reservedCopies)
            {
                if (!bookIds.Contains(copy.BookId))
                    throw new InvalidDataException(
                        $"Reserved copy {copy.Id} references a missing catalog book.");

                var member = eligibleMembers
                    .Skip(memberIndex)
                    .FirstOrDefault(candidate => !_reservations.Any(item =>
                        item.MemberId == candidate.Id &&
                        item.BookId == copy.BookId &&
                        item.Status is ReservationStatus.Pending or ReservationStatus.ReadyForPickup));
                if (member is null)
                {
                    memberIndex = 0;
                    member = eligibleMembers.FirstOrDefault(candidate => !_reservations.Any(item =>
                        item.MemberId == candidate.Id &&
                        item.BookId == copy.BookId &&
                        item.Status is ReservationStatus.Pending or ReservationStatus.ReadyForPickup));
                }
                if (member is null)
                    throw new InvalidDataException(
                        $"Reserved copy {copy.Id} cannot be assigned without duplicating an active member reservation.");

                _reservations.Add(new Reservation
                {
                    Id = Guid.NewGuid(),
                    QueueSequence = Interlocked.Increment(ref _nextQueueSequence),
                    MemberId = member.Id,
                    BookId = copy.BookId,
                    CopyId = copy.Id,
                    RequestedAt = now.AddMinutes(-15 * (reservedCopies.Length - memberIndex)),
                    PickupDeadline = now.AddDays(3),
                    Status = ReservationStatus.ReadyForPickup,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                memberIndex = (memberIndex + 1) % eligibleMembers.Length;
            }

            Volatile.Write(ref _initialized, true);
        }
        finally
        {
            _initializationGate.Release();
        }
    }

    private async Task DispatchPendingReservationsForBookAsync(
        Guid bookId,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            var pending = _reservations
                .Where(item => item.BookId == bookId && item.Status == ReservationStatus.Pending)
                .OrderBy(item => item.RequestedAt)
                .ThenBy(item => item.QueueSequence)
                .FirstOrDefault();
            if (pending is null)
                return;

            var copy = (await copyService.GetCopiesAsync(cancellationToken))
                .Where(item => item.BookId == bookId && item.Status == CopyStatus.Available)
                .OrderBy(item => item.InventoryCode, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (copy is null)
                return;

            await copyService.ReserveCopyAsync(copy.Id, cancellationToken);
            var now = timeProvider.GetUtcNow();
            pending.CopyId = copy.Id;
            pending.PickupDeadline = now.AddDays(3);
            pending.Status = ReservationStatus.ReadyForPickup;
            pending.UpdatedAt = now;
        }
    }

    private async Task<(IReadOnlyList<MemberProfile> Members, IReadOnlyList<Book> Books, IReadOnlyList<BookCopy> Copies)>
        GetRelatedRecordsAsync(CancellationToken cancellationToken)
    {
        var membersTask = memberService.GetMembersAsync(new MemberQuery
        {
            Page = 1,
            PageSize = int.MaxValue,
            SortField = MemberSortField.FullName
        }, cancellationToken);
        var booksTask = bookService.GetBooksAsync(new BookQuery
        {
            Page = 1,
            PageSize = int.MaxValue,
            SortField = BookSortField.Title
        }, cancellationToken);
        var copiesTask = copyService.GetCopiesAsync(cancellationToken);
        await Task.WhenAll(membersTask, booksTask, copiesTask);
        return (membersTask.Result.Items, booksTask.Result.Items, copiesTask.Result);
    }

    private void EnsureCanViewReservations()
    {
        var profile = userSessionService.GetCurrentOperator();
        var isStaffRole = string.Equals(profile.RoleLabel, "Librarian", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(profile.RoleLabel, "Admin", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(profile.RoleLabel, "Administrator", StringComparison.OrdinalIgnoreCase);
        if (profile.Status != ProfileStatus.Active || !isStaffRole)
            throw new UnauthorizedAccessException(
                "Only active librarians or administrators can manage reservations.");
    }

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
        if (query.RequestedFrom.HasValue &&
            query.RequestedThrough.HasValue &&
            query.RequestedFrom.Value.Date > query.RequestedThrough.Value.Date)
        {
            throw new ArgumentException("The end date must be on or after the start date.");
        }
    }

    private static IOrderedEnumerable<ReservationListItem> ApplySorting(
        IEnumerable<ReservationListItem> items,
        ReservationSortField field,
        bool descending)
    {
        return (field, descending) switch
        {
            (ReservationSortField.RequestedAt, false) =>
                items.OrderBy(item => item.RequestedAt).ThenBy(item => item.Id),
            (ReservationSortField.RequestedAt, true) =>
                items.OrderByDescending(item => item.RequestedAt).ThenBy(item => item.Id),
            (ReservationSortField.PickupDeadline, false) =>
                items.OrderBy(item => item.PickupDeadline).ThenBy(item => item.Id),
            (ReservationSortField.PickupDeadline, true) =>
                items.OrderByDescending(item => item.PickupDeadline).ThenBy(item => item.Id),
            (ReservationSortField.Member, false) =>
                items.OrderBy(item => item.MemberName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (ReservationSortField.Member, true) =>
                items.OrderByDescending(item => item.MemberName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (ReservationSortField.BookTitle, false) =>
                items.OrderBy(item => item.BookTitle, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (ReservationSortField.BookTitle, true) =>
                items.OrderByDescending(item => item.BookTitle, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (ReservationSortField.Status, false) =>
                items.OrderBy(item => item.Status).ThenBy(item => item.Id),
            (ReservationSortField.Status, true) =>
                items.OrderByDescending(item => item.Status).ThenBy(item => item.Id),
            (ReservationSortField.QueueSequence, false) =>
                items.OrderBy(item => item.Reservation.QueueSequence).ThenBy(item => item.Id),
            (ReservationSortField.QueueSequence, true) =>
                items.OrderByDescending(item => item.Reservation.QueueSequence).ThenBy(item => item.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
    }
}
