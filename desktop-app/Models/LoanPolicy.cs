namespace BiblioFlow.Desktop.Models;

/// <summary>
/// Loan rules enforced by the create_loan, pickup_reservation and renew_loan database functions.
/// </summary>
public static class LoanPolicy
{
    public const int LoanPeriodDays = 14;
    public const int MaximumRenewals = 2;
    public const int ReservationPickupHours = 72;
}
