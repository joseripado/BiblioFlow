using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public enum LoanDetailsAction
{
    Closed,
    ReturnRequested,
    RenewRequested
}

public interface ILoanDialogService
{
    Task<Loan?> ShowCreateLoanAsync();
    Task<LoanDetailsAction> ShowLoanDetailsAsync(LoanListItem loan);
}
