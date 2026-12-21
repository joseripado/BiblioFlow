using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Dao;

/// <summary>
/// DAO pattern: data access for loans (table loans and the create_loan, return_loan and
/// renew_loan RPCs). It only runs queries and maps rows; permissions, validation, the
/// reservation-priority rule and error messages stay in SupabaseLoanService.
/// <paramref name="now"/> parameters are used to show active loans past their due date as overdue.
/// </summary>
public interface ILoanDao
{
    Task<PagedResult<LoanListItem>> GetPageAsync(
        LoanQuery query,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    /// <summary>Loans marked overdue plus active loans already past their due date.</summary>
    Task<int> CountOverdueAsync(DateTimeOffset now, CancellationToken cancellationToken = default);

    Task<LoanListItem?> GetByIdAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>Profiles with an active status, the only ones that can borrow.</summary>
    Task<IReadOnlyList<MemberProfile>> GetActiveProfilesAsync(CancellationToken cancellationToken = default);

    /// <summary>Copies whose status is available.</summary>
    Task<IReadOnlyList<BookCopy>> GetAvailableCopiesAsync(CancellationToken cancellationToken = default);

    /// <summary>Books that have at least one pending reservation.</summary>
    Task<IReadOnlySet<Guid>> GetBookIdsWithPendingReservationsAsync(CancellationToken cancellationToken = default);

    Task<Loan> CreateAsync(Guid copyId, Guid memberId, DateTimeOffset now, CancellationToken cancellationToken = default);

    Task<Loan> ReturnAsync(Guid loanId, DateTimeOffset now, CancellationToken cancellationToken = default);

    Task<Loan> RenewAsync(Guid loanId, DateTimeOffset now, CancellationToken cancellationToken = default);
}
