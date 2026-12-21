using BiblioFlow.Desktop.Dao;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using static BiblioFlow.Desktop.Services.SupabaseRecordMapping;

namespace BiblioFlow.Desktop.Services;

/// <summary>
/// Loan rules (permissions, validation, reservation priority, error messages) on top of
/// <see cref="ILoanDao"/>, which does the actual Supabase data access. Every state change goes
/// through the create_loan, return_loan and renew_loan RPCs, which own loan dates, copy
/// statuses, sanctions and reservation dispatching.
/// </summary>
public sealed class SupabaseLoanService : ILoanService, IOverdueLoanCountService
{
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

    private readonly ILoanDao _loanDao;
    private readonly IUserSessionService _userSessionService;
    private readonly TimeProvider _timeProvider;

    public SupabaseLoanService(
        SupabaseDataRestClient dataClient,
        IUserSessionService userSessionService,
        TimeProvider timeProvider)
        : this(new DaoFactory(dataClient).CreateLoanDao(), userSessionService, timeProvider)
    {
    }

    public SupabaseLoanService(
        ILoanDao loanDao,
        IUserSessionService userSessionService,
        TimeProvider timeProvider)
    {
        _loanDao = loanDao ?? throw new ArgumentNullException(nameof(loanDao));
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
        return await _loanDao.GetPageAsync(query, _timeProvider.GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// Exact count of overdue loans: rows already marked overdue plus active loans past their due date
    /// (the maintenance job may not have run yet).
    /// </summary>
    public async Task<int> GetOverdueLoanCountAsync(CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        return await _loanDao.CountOverdueAsync(_timeProvider.GetUtcNow(), cancellationToken);
    }

    public async Task<LoanListItem?> GetLoanByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (id == Guid.Empty)
            return null;

        return await _loanDao.GetByIdAsync(id, _timeProvider.GetUtcNow(), cancellationToken);
    }

    public async Task<IReadOnlyList<MemberProfile>> GetEligibleMembersAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        return await _loanDao.GetActiveProfilesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BookCopy>> GetAvailableCopiesAsync(
        CancellationToken cancellationToken = default) =>
        (await GetLoanableCopiesAsync(cancellationToken)).Copies;

    public async Task<LoanableCopies> GetLoanableCopiesAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        var copiesTask = _loanDao.GetAvailableCopiesAsync(cancellationToken);
        var reservedBooksTask = _loanDao.GetBookIdsWithPendingReservationsAsync(cancellationToken);
        await Task.WhenAll(copiesTask, reservedBooksTask);

        // Only reservations still waiting for a copy take priority over a new loan; a
        // ready_for_pickup reservation already has its own reserved copy (see create_loan).
        var available = copiesTask.Result;
        var loanable = available.Where(copy => !reservedBooksTask.Result.Contains(copy.BookId)).ToArray();
        return new LoanableCopies(loanable, available.Count - loanable.Length);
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

        return await TranslateRpcErrorsAsync(
            () => _loanDao.CreateAsync(copyId, memberId, _timeProvider.GetUtcNow(), cancellationToken),
            CreateErrors);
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

        return await TranslateRpcErrorsAsync(
            () => _loanDao.ReturnAsync(loanId, _timeProvider.GetUtcNow(), cancellationToken),
            ReturnErrors);
    }

    public async Task<Loan> RenewLoanAsync(
        Guid loanId,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (loanId == Guid.Empty)
            throw new ArgumentException("A valid loan is required.", nameof(loanId));

        return await TranslateRpcErrorsAsync(
            () => _loanDao.RenewAsync(loanId, _timeProvider.GetUtcNow(), cancellationToken),
            RenewErrors);
    }

    // Turns known database messages into the exceptions and texts the screens show.
    private static async Task<Loan> TranslateRpcErrorsAsync(
        Func<Task<Loan>> rpcCall,
        IReadOnlyDictionary<string, Func<Exception>> knownErrors)
    {
        try
        {
            return await rpcCall();
        }
        catch (SupabaseDataException exception)
        {
            throw MapRpcError(
                exception,
                "Only active librarians or administrators can manage loans.",
                knownErrors);
        }
    }

    private void EnsureStaff()
    {
        var current = _userSessionService.GetCurrentOperator();
        if (current.Status != ProfileStatus.Active || current.RoleLabel is not ("Librarian" or "Admin"))
            throw new UnauthorizedAccessException("Only active librarians or administrators can manage loans.");
    }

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
}
