using System.IO;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services.Mock;

public sealed class MockLoanService : ILoanService
{
    private readonly ICopyService _copyService;
    private readonly IMemberService _memberService;
    private readonly IReservationService _reservationService;
    private readonly IUserSessionService _userSessionService;
    private readonly MockSanctionStore _sanctionStore;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _initializationGate = new(1, 1);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly List<Loan> _loans = [];
    private bool _initialized;

    public MockLoanService(
        ICopyService copyService,
        IMemberService memberService,
        IUserSessionService userSessionService,
        IReservationService reservationService,
        MockSanctionStore sanctionStore,
        TimeProvider timeProvider)
    {
        _copyService = copyService ?? throw new ArgumentNullException(nameof(copyService));
        _memberService = memberService ?? throw new ArgumentNullException(nameof(memberService));
        _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        _reservationService = reservationService ?? throw new ArgumentNullException(nameof(reservationService));
        _sanctionStore = sanctionStore ?? throw new ArgumentNullException(nameof(sanctionStore));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<PagedResult<LoanListItem>> GetLoansAsync(
        LoanQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateQuery(query);
        EnsureOperatorCanProcessLoans();
        await EnsureInitializedAsync(cancellationToken);

        Loan[] loans;
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            RefreshOverdueStatuses(DateTime.Now);
            loans = _loans.Select(loan => loan.Clone()).ToArray();
        }
        finally
        {
            _writeGate.Release();
        }

        var (members, copies) = await GetRelatedRecordsAsync(cancellationToken);
        var memberById = members.ToDictionary(member => member.Id);
        var copyById = copies.ToDictionary(copy => copy.Id);
        var items = loans.Select(loan =>
        {
            if (!memberById.TryGetValue(loan.MemberId, out var member))
                throw new InvalidDataException($"Loan {loan.Id} references a missing member.");
            if (!copyById.TryGetValue(loan.CopyId, out var copy))
                throw new InvalidDataException($"Loan {loan.Id} references a missing physical copy.");
            return new LoanListItem(loan, member, copy);
        });

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var search = query.SearchText.Trim();
            items = items.Where(item =>
                item.MemberName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.BookTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.InventoryCode.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        if (query.Status.HasValue)
            items = items.Where(item => item.Status == query.Status.Value);
        if (query.OverdueOnly)
            items = items.Where(item => item.Status == LoanStatus.Overdue);

        var ordered = ApplySorting(items, query.SortField, query.SortDescending);
        var materialized = ordered.ToList();
        var totalCount = materialized.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)query.PageSize));
        var currentPage = Math.Min(query.Page, totalPages);

        cancellationToken.ThrowIfCancellationRequested();
        return new PagedResult<LoanListItem>
        {
            Items = materialized
                .Skip((currentPage - 1) * query.PageSize)
                .Take(query.PageSize)
                .ToArray(),
            TotalCount = totalCount,
            Page = currentPage,
            PageSize = query.PageSize
        };
    }

    public async Task<LoanListItem?> GetLoanByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await GetLoansAsync(new LoanQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);
        return result.Items.FirstOrDefault(item => item.Id == id);
    }

    public async Task<IReadOnlyList<MemberProfile>> GetEligibleMembersAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureOperatorCanProcessLoans();
        var members = await _memberService.GetMembersAsync(new MemberQuery
        {
            Page = 1,
            PageSize = int.MaxValue,
            SortField = MemberSortField.FullName
        }, cancellationToken);
        return members.Items
            .Where(member => member.Status == ProfileStatus.Active)
            .ToArray();
    }

    public async Task<IReadOnlyList<BookCopy>> GetAvailableCopiesAsync(
        CancellationToken cancellationToken = default) =>
        (await GetLoanableCopiesAsync(cancellationToken)).Copies;

    public async Task<LoanableCopies> GetLoanableCopiesAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureOperatorCanProcessLoans();
        await EnsureInitializedAsync(cancellationToken);

        Guid[] activeCopyIds;
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            RefreshOverdueStatuses(DateTime.Now);
            activeCopyIds = _loans
                .Where(loan => loan.Status is LoanStatus.Active or LoanStatus.Overdue)
                .Select(loan => loan.CopyId)
                .ToArray();
        }
        finally
        {
            _writeGate.Release();
        }

        var copies = await _copyService.GetCopiesAsync(cancellationToken);
        var booksWithReservations = new HashSet<Guid>();
        foreach (var bookId in copies.Select(copy => copy.BookId).Distinct())
        {
            if (await _reservationService.HasOutstandingReservationsAsync(bookId, cancellationToken))
                booksWithReservations.Add(bookId);
        }

        var available = copies
            .Where(copy => copy.Status == CopyStatus.Available && !activeCopyIds.Contains(copy.Id))
            .ToArray();
        var loanable = available
            .Where(copy => !booksWithReservations.Contains(copy.BookId))
            .OrderBy(copy => copy.InventoryCode, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new LoanableCopies(loanable, available.Length - loanable.Length);
    }

    public Task<Loan> CreateLoanAsync(
        Guid memberId,
        Guid copyId,
        CancellationToken cancellationToken = default)
    {
        var loanDate = _timeProvider.GetLocalNow().DateTime;
        return CreateLoanAsync(memberId, copyId, loanDate, loanDate.AddDays(LoanPolicy.LoanPeriodDays), cancellationToken);
    }

    /// <summary>
    /// Mock-only seeding hook that allows explicit dates (for example, to simulate late returns in tests).
    /// </summary>
    public async Task<Loan> CreateLoanAsync(
        Guid memberId,
        Guid copyId,
        DateTime loanDate,
        DateTime dueDate,
        CancellationToken cancellationToken = default)
    {
        EnsureOperatorCanProcessLoans();
        if (memberId == Guid.Empty)
            throw new ArgumentException("Select an active member.", nameof(memberId));
        if (copyId == Guid.Empty)
            throw new ArgumentException("Select an available physical copy.", nameof(copyId));
        if (loanDate == default)
            throw new ArgumentException("A loan date is required.", nameof(loanDate));
        if (dueDate == default)
            throw new ArgumentException("A due date is required.", nameof(dueDate));
        if (dueDate < loanDate)
            throw new ArgumentException("The due date cannot be earlier than the loan date.", nameof(dueDate));

        await EnsureInitializedAsync(cancellationToken);
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            RefreshOverdueStatuses(DateTime.Now);
            if (_loans.Any(loan =>
                    loan.CopyId == copyId &&
                    loan.Status is LoanStatus.Active or LoanStatus.Overdue))
            {
                throw new InvalidOperationException("This physical copy already has an active loan.");
            }

            var member = await _memberService.GetMemberByIdAsync(memberId, cancellationToken)
                ?? throw new KeyNotFoundException("The selected member could not be found.");
            if (member.Status != ProfileStatus.Active)
                throw new InvalidOperationException("Only members with an active account can borrow books.");

            var copy = await _copyService.GetCopyByIdAsync(copyId, cancellationToken)
                ?? throw new KeyNotFoundException("The selected physical copy could not be found.");
            if (copy.Status != CopyStatus.Available)
                throw new InvalidOperationException("Only available physical copies can be loaned.");
            if (await _reservationService.HasOutstandingReservationsAsync(copy.BookId, cancellationToken))
            {
                throw new InvalidOperationException(
                    "Outstanding reservations have priority over a new loan.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await _copyService.UpdateCopyAsync(CreateCopyWithStatus(
                copy,
                CopyStatus.OnLoan,
                hasLoanHistory: true), CancellationToken.None);

            var now = DateTime.Now;
            var loan = new Loan
            {
                Id = Guid.NewGuid(),
                MemberId = member.Id,
                CopyId = copy.Id,
                LoanDate = loanDate,
                DueDate = dueDate,
                Status = dueDate < now ? LoanStatus.Overdue : LoanStatus.Active,
                CreatedAt = now,
                UpdatedAt = now
            };
            _loans.Add(loan);
            return loan.Clone();
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<Loan> RegisterReturnAsync(
        Guid loanId,
        CancellationToken cancellationToken = default)
    {
        EnsureOperatorCanProcessLoans();
        if (loanId == Guid.Empty)
            throw new ArgumentException("A valid loan is required.", nameof(loanId));

        await EnsureInitializedAsync(cancellationToken);
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            var loan = _loans.FirstOrDefault(item => item.Id == loanId)
                ?? throw new KeyNotFoundException("The selected loan could not be found.");
            if (loan.Status == LoanStatus.Returned || loan.ReturnDate.HasValue)
                throw new InvalidOperationException("This loan has already been returned.");

            var copy = await _copyService.GetCopyByIdAsync(loan.CopyId, cancellationToken)
                ?? throw new KeyNotFoundException("The physical copy associated with this loan could not be found.");
            var returnInstant = _timeProvider.GetUtcNow();
            var returnDate = returnInstant.LocalDateTime;
            if (returnDate < loan.LoanDate)
                throw new InvalidOperationException("The return date cannot be earlier than the loan date.");

            cancellationToken.ThrowIfCancellationRequested();
            if (copy.Status == CopyStatus.OnLoan)
            {
                await _copyService.UpdateCopyAsync(CreateCopyWithStatus(
                    copy,
                    CopyStatus.Available,
                    hasLoanHistory: true), CancellationToken.None);
            }
            else if (copy.Status != CopyStatus.Available)
            {
                throw new InvalidOperationException(
                    "The physical copy is unavailable and cannot be returned to circulation.");
            }

            loan.ReturnDate = returnDate;
            loan.Status = LoanStatus.Returned;
            loan.UpdatedAt = returnDate;
            var sanction = _sanctionStore.CreateForLateReturn(loan, returnInstant);
            if (sanction is not null)
            {
                await _memberService.SynchronizeSanctionStatusAsync(
                    loan.MemberId,
                    hasActiveSanction: true,
                    CancellationToken.None);
            }
            await _reservationService.DispatchPendingReservationsAsync(copy.BookId, CancellationToken.None);
            return loan.Clone();
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<Loan> RenewLoanAsync(
        Guid loanId,
        CancellationToken cancellationToken = default)
    {
        EnsureOperatorCanProcessLoans();
        if (loanId == Guid.Empty)
            throw new ArgumentException("A valid loan is required.", nameof(loanId));

        await EnsureInitializedAsync(cancellationToken);
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            RefreshOverdueStatuses(DateTime.Now);
            var index = _loans.FindIndex(item => item.Id == loanId);
            if (index < 0)
                throw new KeyNotFoundException("The selected loan could not be found.");

            var loan = _loans[index];
            if (loan.Status != LoanStatus.Active || loan.DueDate <= DateTime.Now)
                throw new InvalidOperationException("Only current, non-overdue loans can be renewed.");
            if (loan.RenewalsCount >= LoanPolicy.MaximumRenewals)
            {
                throw new InvalidOperationException(
                    $"This loan has reached the limit of {LoanPolicy.MaximumRenewals} renewals.");
            }

            var copy = await _copyService.GetCopyByIdAsync(loan.CopyId, cancellationToken)
                ?? throw new KeyNotFoundException("The physical copy associated with this loan could not be found.");
            if (await _reservationService.HasOutstandingReservationsAsync(copy.BookId, cancellationToken))
            {
                throw new InvalidOperationException(
                    "This loan cannot be renewed while the book has active reservations.");
            }

            var renewed = new Loan
            {
                Id = loan.Id,
                MemberId = loan.MemberId,
                CopyId = loan.CopyId,
                LoanDate = loan.LoanDate,
                DueDate = loan.DueDate.AddDays(LoanPolicy.LoanPeriodDays),
                RenewalsCount = loan.RenewalsCount + 1,
                Status = LoanStatus.Active,
                CreatedAt = loan.CreatedAt,
                UpdatedAt = DateTime.Now
            };
            _loans[index] = renewed;
            return renewed.Clone();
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

            EnsureOperatorCanProcessLoans();
            var (members, copies) = await GetRelatedRecordsAsync(cancellationToken);
            var activeMembers = members
                .Where(member => member.Status == ProfileStatus.Active)
                .OrderBy(member => member.FullName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var onLoanCopies = copies
                .Where(copy => copy.Status == CopyStatus.OnLoan)
                .OrderBy(copy => copy.InventoryCode, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (activeMembers.Length > 0)
            {
                var today = DateTime.Today;
                for (var index = 0; index < onLoanCopies.Length; index++)
                {
                    var isOverdue = index % 3 == 0;
                    var loanDate = today.AddDays(isOverdue ? -21 : -5);
                    var dueDate = loanDate.AddDays(14);
                    _loans.Add(new Loan
                    {
                        Id = Guid.NewGuid(),
                        MemberId = activeMembers[index % activeMembers.Length].Id,
                        CopyId = onLoanCopies[index].Id,
                        LoanDate = loanDate,
                        DueDate = dueDate,
                        Status = isOverdue ? LoanStatus.Overdue : LoanStatus.Active,
                        CreatedAt = loanDate,
                        UpdatedAt = loanDate
                    });
                }
            }

            SeedSanctionHistory(members, copies);
            Volatile.Write(ref _initialized, true);
        }
        finally
        {
            _initializationGate.Release();
        }
    }

    private void SeedSanctionHistory(
        IReadOnlyList<MemberProfile> members,
        IReadOnlyList<BookCopy> copies)
    {
        var sanctionedMembers = members
            .Where(member => member.Status == ProfileStatus.Sanctioned)
            .OrderBy(member => member.FullName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var historicalCopies = copies
            .OrderBy(copy => copy.InventoryCode, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (historicalCopies.Length == 0)
            return;

        var now = _timeProvider.GetUtcNow();
        for (var index = 0; index < sanctionedMembers.Length; index++)
        {
            var returnedAt = now.AddDays(-index - 1);
            var lateDays = index + 4;
            var dueAt = returnedAt.AddDays(-lateDays);
            var loanDate = dueAt.AddDays(-14).LocalDateTime;
            var dueDate = dueAt.LocalDateTime;
            var returnDate = returnedAt.LocalDateTime;
            var loan = new Loan
            {
                Id = Guid.NewGuid(),
                MemberId = sanctionedMembers[index].Id,
                CopyId = historicalCopies[index % historicalCopies.Length].Id,
                LoanDate = loanDate,
                DueDate = dueDate,
                ReturnDate = returnDate,
                Status = LoanStatus.Returned,
                CreatedAt = loanDate,
                UpdatedAt = returnDate
            };
            _loans.Add(loan);
            _sanctionStore.CreateForLateReturn(loan, returnedAt);
        }
    }

    private async Task<(IReadOnlyList<MemberProfile> Members, IReadOnlyList<BookCopy> Copies)>
        GetRelatedRecordsAsync(CancellationToken cancellationToken)
    {
        var membersTask = _memberService.GetMembersAsync(new MemberQuery
        {
            Page = 1,
            PageSize = int.MaxValue,
            SortField = MemberSortField.FullName
        }, cancellationToken);
        var copiesTask = _copyService.GetCopiesAsync(cancellationToken);
        await Task.WhenAll(membersTask, copiesTask);
        return (membersTask.Result.Items, copiesTask.Result);
    }

    private void RefreshOverdueStatuses(DateTime now)
    {
        foreach (var loan in _loans)
        {
            if (loan.Status == LoanStatus.Active && !loan.ReturnDate.HasValue && loan.DueDate < now)
            {
                loan.Status = LoanStatus.Overdue;
                loan.UpdatedAt = now;
            }
        }
    }

    private void EnsureOperatorCanProcessLoans()
    {
        var currentOperator = _userSessionService.GetCurrentOperator();
        var isStaffRole = string.Equals(currentOperator.RoleLabel, "Librarian", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(currentOperator.RoleLabel, "Admin", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(currentOperator.RoleLabel, "Administrator", StringComparison.OrdinalIgnoreCase);
        if (currentOperator.Status != ProfileStatus.Active || !isStaffRole)
            throw new UnauthorizedAccessException("Only active librarians or administrators can manage loans.");
    }

    private static BookCopy CreateCopyWithStatus(BookCopy copy, CopyStatus status, bool hasLoanHistory) => new()
    {
        Id = copy.Id,
        BookId = copy.BookId,
        InventoryCode = copy.InventoryCode,
        Location = copy.Location,
        Status = status,
        HasLoanHistory = hasLoanHistory,
        CreatedAt = copy.CreatedAt,
        UpdatedAt = DateTime.Now,
        BookTitle = copy.BookTitle,
        BookIsbn = copy.BookIsbn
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

    private static IOrderedEnumerable<LoanListItem> ApplySorting(
        IEnumerable<LoanListItem> items,
        LoanSortField field,
        bool descending)
    {
        return (field, descending) switch
        {
            (LoanSortField.LoanDate, false) => items.OrderBy(item => item.LoanDate).ThenBy(item => item.Id),
            (LoanSortField.LoanDate, true) => items.OrderByDescending(item => item.LoanDate).ThenBy(item => item.Id),
            (LoanSortField.DueDate, false) => items.OrderBy(item => item.DueDate).ThenBy(item => item.Id),
            (LoanSortField.DueDate, true) => items.OrderByDescending(item => item.DueDate).ThenBy(item => item.Id),
            (LoanSortField.Member, false) => items.OrderBy(item => item.MemberName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (LoanSortField.Member, true) => items.OrderByDescending(item => item.MemberName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (LoanSortField.Status, false) => items.OrderBy(item => item.Status).ThenBy(item => item.Id),
            (LoanSortField.Status, true) => items.OrderByDescending(item => item.Status).ThenBy(item => item.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
    }
}
