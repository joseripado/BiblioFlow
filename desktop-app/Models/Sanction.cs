using System.Globalization;

namespace BiblioFlow.Desktop.Models;

public sealed class Sanction
{
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");

    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public Guid LoanId { get; init; }
    public DateTimeOffset StartDate { get; init; }
    public DateTimeOffset EndDate { get; init; }
    public required string Reason { get; init; }
    public SanctionStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }

    public string StatusLabel => Status switch
    {
        SanctionStatus.Active => "Active",
        SanctionStatus.Expired => "Expired",
        SanctionStatus.Cancelled => "Cancelled",
        _ => "Active"
    };

    public string StartDateFormatted => StartDate.ToString("MMM d, yyyy h:mm tt", EnglishCulture);
    public string EndDateFormatted => EndDate.ToString("MMM d, yyyy h:mm tt", EnglishCulture);

    public Sanction Clone() => new()
    {
        Id = Id,
        UserId = UserId,
        LoanId = LoanId,
        StartDate = StartDate,
        EndDate = EndDate,
        Reason = Reason,
        Status = Status,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };
}

public sealed class SanctionListItem(Sanction sanction, MemberProfile member, LoanListItem loan)
{
    public Sanction Sanction { get; } = sanction ?? throw new ArgumentNullException(nameof(sanction));
    public MemberProfile Member { get; } = member ?? throw new ArgumentNullException(nameof(member));
    public LoanListItem Loan { get; } = loan ?? throw new ArgumentNullException(nameof(loan));

    public Guid Id => Sanction.Id;
    public Guid UserId => Sanction.UserId;
    public Guid LoanId => Sanction.LoanId;
    public string MemberName => Member.FullName;
    public string MemberEmail => Member.EmailDisplay;
    public string MemberStatusLabel => Member.StatusLabel;
    public string BookTitle => Loan.BookTitle;
    public string InventoryCode => Loan.InventoryCode;
    public DateTime LoanDate => Loan.LoanDate;
    public DateTime DueDate => Loan.DueDate;
    public DateTime? ReturnDate => Loan.ReturnDate;
    public string Reason => Sanction.Reason;
    public SanctionStatus Status => Sanction.Status;
    public string StatusLabel => Sanction.StatusLabel;
    public string StartDateFormatted => Sanction.StartDateFormatted;
    public string EndDateFormatted => Sanction.EndDateFormatted;
}
