using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface ILoanService
{
    Task<PagedResult<LoanListItem>> GetLoansAsync(
        LoanQuery query,
        CancellationToken cancellationToken = default);
    Task<LoanListItem?> GetLoanByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MemberProfile>> GetEligibleMembersAsync(
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BookCopy>> GetAvailableCopiesAsync(
        CancellationToken cancellationToken = default);
    /// <summary>
    /// Loanable copies together with the number of available copies hidden because their
    /// book has outstanding reservations.
    /// </summary>
    Task<LoanableCopies> GetLoanableCopiesAsync(
        CancellationToken cancellationToken = default);
    /// <summary>
    /// Creates a loan starting now and due <see cref="LoanPolicy.LoanPeriodDays"/> days later.
    /// Loan dates are always assigned by the backend.
    /// </summary>
    Task<Loan> CreateLoanAsync(
        Guid memberId,
        Guid copyId,
        CancellationToken cancellationToken = default);
    Task<Loan> RegisterReturnAsync(
        Guid loanId,
        CancellationToken cancellationToken = default);
    Task<Loan> RenewLoanAsync(
        Guid loanId,
        CancellationToken cancellationToken = default);
}
