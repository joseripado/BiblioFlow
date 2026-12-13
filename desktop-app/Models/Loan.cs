using System.Globalization;

namespace BiblioFlow.Desktop.Models;

public sealed class Loan
{
    public Guid Id { get; init; }
    public Guid MemberId { get; init; }
    public Guid CopyId { get; init; }
    public DateTime LoanDate { get; init; }
    public DateTime DueDate { get; init; }
    public DateTime? ReturnDate { get; set; }
    public int RenewalsCount { get; init; }
    public LoanStatus Status { get; set; }
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public string StatusLabel => Status switch
    {
        LoanStatus.Active => "Active",
        LoanStatus.Overdue => "Overdue",
        LoanStatus.Returned => "Returned",
        _ => "Active"
    };

    public Loan Clone() => new()
    {
        Id = Id,
        MemberId = MemberId,
        CopyId = CopyId,
        LoanDate = LoanDate,
        DueDate = DueDate,
        ReturnDate = ReturnDate,
        RenewalsCount = RenewalsCount,
        Status = Status,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };
}

public sealed class LoanListItem(Loan loan, MemberProfile member, BookCopy copy)
{
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");

    public Loan Loan { get; } = loan ?? throw new ArgumentNullException(nameof(loan));
    public MemberProfile Member { get; } = member ?? throw new ArgumentNullException(nameof(member));
    public BookCopy Copy { get; } = copy ?? throw new ArgumentNullException(nameof(copy));

    public Guid Id => Loan.Id;
    public Guid MemberId => Loan.MemberId;
    public Guid CopyId => Loan.CopyId;
    public string MemberName => Member.FullName;
    public string MemberEmail => Member.EmailDisplay;
    public string BookTitle => Copy.BookTitle;
    public string InventoryCode => Copy.InventoryCode;
    public DateTime LoanDate => Loan.LoanDate;
    public DateTime DueDate => Loan.DueDate;
    public DateTime? ReturnDate => Loan.ReturnDate;
    public int RenewalsCount => Loan.RenewalsCount;
    public bool CanRenew => Loan.Status == LoanStatus.Active && Loan.RenewalsCount < LoanPolicy.MaximumRenewals;
    public LoanStatus Status => Loan.Status;
    public string StatusLabel => Loan.StatusLabel;
    public string LoanDateFormatted => LoanDate.ToString("MMM d, yyyy", EnglishCulture);
    public string DueDateFormatted => DueDate.ToString("MMM d, yyyy", EnglishCulture);
    public string ReturnDateFormatted => ReturnDate?.ToString("MMM d, yyyy", EnglishCulture) ?? "—";
}
