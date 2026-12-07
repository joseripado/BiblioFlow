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
    Task<Loan> CreateLoanAsync(
        Guid memberId,
        Guid copyId,
        DateTime loanDate,
        DateTime dueDate,
        CancellationToken cancellationToken = default);
    Task<Loan> RegisterReturnAsync(
        Guid loanId,
        CancellationToken cancellationToken = default);
}
