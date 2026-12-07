namespace BiblioFlow.Desktop.Models;

public enum LoanVisualStatus
{
    Active,
    DueSoon,
    Overdue,
    Returned
}

public sealed class RecentLoanItem
{
    public required string LoanCode { get; init; }
    public required string MemberName { get; init; }
    public required string MemberEmail { get; init; }
    public required string BookTitle { get; init; }
    public required string InventoryCode { get; init; }
    public required DateTime LoanDate { get; init; }
    public required DateTime DueDate { get; init; }
    public required LoanVisualStatus Status { get; init; }

    public string LoanDateFormatted => LoanDate.ToString("MM/dd/yyyy",
        System.Globalization.CultureInfo.GetCultureInfo("en-US"));
    public string DueDateFormatted => DueDate.ToString("MM/dd/yyyy",
        System.Globalization.CultureInfo.GetCultureInfo("en-US"));

    public string StatusLabel => Status switch
    {
        LoanVisualStatus.Active => "Active",
        LoanVisualStatus.DueSoon => "Due Soon",
        LoanVisualStatus.Overdue => "Overdue",
        LoanVisualStatus.Returned => "Returned",
        _ => "Active"
    };
}
