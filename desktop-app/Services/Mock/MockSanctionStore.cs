using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Mock;

public sealed class MockSanctionStore
{
    private readonly object _sync = new();
    private readonly List<Sanction> _sanctions = [];

    public Sanction? CreateForLateReturn(Loan loan, DateTimeOffset returnDate)
    {
        ArgumentNullException.ThrowIfNull(loan);

        var overdueSeconds = (returnDate - new DateTimeOffset(loan.DueDate)).TotalSeconds;
        if (overdueSeconds <= 0)
            return null;

        var lateDays = checked((int)Math.Ceiling(overdueSeconds / TimeSpan.FromDays(1).TotalSeconds));
        lock (_sync)
        {
            var existing = _sanctions.FirstOrDefault(sanction =>
                sanction.LoanId == loan.Id &&
                sanction.Status == SanctionStatus.Active);
            if (existing is not null)
                return existing.Clone();

            var sanction = new Sanction
            {
                Id = Guid.NewGuid(),
                UserId = loan.MemberId,
                LoanId = loan.Id,
                StartDate = returnDate,
                EndDate = returnDate.AddDays(lateDays),
                Reason = $"Late return: {lateDays} day(s)",
                Status = SanctionStatus.Active,
                CreatedAt = returnDate,
                UpdatedAt = returnDate
            };
            _sanctions.Add(sanction);
            return sanction.Clone();
        }
    }

    public IReadOnlyList<Sanction> GetAll()
    {
        lock (_sync)
            return _sanctions.Select(sanction => sanction.Clone()).ToArray();
    }

    public IReadOnlySet<Guid> ExpireDueSanctions(DateTimeOffset now)
    {
        lock (_sync)
        {
            var affectedMembers = new HashSet<Guid>();
            foreach (var sanction in _sanctions)
            {
                if (sanction.Status != SanctionStatus.Active || sanction.EndDate > now)
                    continue;

                sanction.Status = SanctionStatus.Expired;
                sanction.UpdatedAt = now;
                affectedMembers.Add(sanction.UserId);
            }

            return affectedMembers;
        }
    }

    public bool HasActiveSanction(Guid memberId, DateTimeOffset now)
    {
        lock (_sync)
        {
            return _sanctions.Any(sanction =>
                sanction.UserId == memberId &&
                sanction.Status == SanctionStatus.Active &&
                sanction.EndDate > now);
        }
    }
}
