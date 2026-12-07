using System.IO;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services.Mock;

public sealed class MockSanctionService(
    ILoanService loanService,
    IMemberService memberService,
    IUserSessionService userSessionService,
    MockSanctionStore sanctionStore,
    TimeProvider timeProvider) : ISanctionService
{
    public async Task<PagedResult<SanctionListItem>> GetSanctionsAsync(
        SanctionQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateQuery(query);
        EnsureCanViewSanctions();

        var loansTask = loanService.GetLoansAsync(new LoanQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);
        await loansTask;
        await ProcessDailyMaintenanceAsync(cancellationToken);

        var membersTask = memberService.GetMembersAsync(new MemberQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);
        await membersTask;

        var memberById = membersTask.Result.Items.ToDictionary(member => member.Id);
        var loanById = loansTask.Result.Items.ToDictionary(loan => loan.Id);
        IEnumerable<SanctionListItem> items = sanctionStore.GetAll().Select(sanction =>
        {
            if (!memberById.TryGetValue(sanction.UserId, out var member))
                throw new InvalidDataException($"Sanction {sanction.Id} references a missing member.");
            if (!loanById.TryGetValue(sanction.LoanId, out var loan))
                throw new InvalidDataException($"Sanction {sanction.Id} references a missing loan.");
            if (loan.MemberId != sanction.UserId)
                throw new InvalidDataException($"Sanction {sanction.Id} does not match its loan member.");

            return new SanctionListItem(sanction, member, loan);
        });

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var search = query.SearchText.Trim();
            items = items.Where(item =>
                item.MemberName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.MemberEmail.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.BookTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.InventoryCode.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.Reason.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.Id.ToString().Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.LoanId.ToString().Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        if (query.Status.HasValue)
            items = items.Where(item => item.Status == query.Status.Value);
        if (query.StartFrom.HasValue)
            items = items.Where(item => item.Sanction.StartDate.Date >= query.StartFrom.Value.Date);
        if (query.StartThrough.HasValue)
            items = items.Where(item => item.Sanction.StartDate.Date <= query.StartThrough.Value.Date);

        var ordered = ApplySorting(items, query.SortField, query.SortDescending).ToList();
        var totalCount = ordered.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)query.PageSize));
        var page = Math.Min(query.Page, totalPages);
        cancellationToken.ThrowIfCancellationRequested();

        return new PagedResult<SanctionListItem>
        {
            Items = ordered.Skip((page - 1) * query.PageSize).Take(query.PageSize).ToArray(),
            TotalCount = totalCount,
            Page = page,
            PageSize = query.PageSize
        };
    }

    public async Task<SanctionListItem?> GetSanctionByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await GetSanctionsAsync(new SanctionQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);
        return result.Items.FirstOrDefault(item => item.Id == id);
    }

    private async Task ProcessDailyMaintenanceAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        sanctionStore.ExpireDueSanctions(now);

        var members = await memberService.GetMembersAsync(new MemberQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);
        foreach (var member in members.Items)
        {
            var hasActiveSanction = sanctionStore.HasActiveSanction(member.Id, now);
            await memberService.SynchronizeSanctionStatusAsync(
                member.Id,
                hasActiveSanction,
                cancellationToken);
        }
    }

    private void EnsureCanViewSanctions()
    {
        var currentOperator = userSessionService.GetCurrentOperator();
        var isStaffRole = string.Equals(currentOperator.RoleLabel, "Librarian", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(currentOperator.RoleLabel, "Admin", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(currentOperator.RoleLabel, "Administrator", StringComparison.OrdinalIgnoreCase);
        if (currentOperator.Status != ProfileStatus.Active || !isStaffRole)
            throw new UnauthorizedAccessException("Only active library staff can view sanctions.");
    }

    private static void ValidateQuery(SanctionQuery query)
    {
        if (query.Page < 1)
            throw new ArgumentOutOfRangeException(nameof(query.Page), "Page must be greater than zero.");
        if (query.PageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(query.PageSize), "Page size must be greater than zero.");
        if (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
            throw new ArgumentOutOfRangeException(nameof(query.Status), "Select a valid sanction status.");
        if (!Enum.IsDefined(query.SortField))
            throw new ArgumentOutOfRangeException(nameof(query.SortField), "Select a valid sort field.");
        if (query.StartFrom.HasValue &&
            query.StartThrough.HasValue &&
            query.StartFrom.Value.Date > query.StartThrough.Value.Date)
        {
            throw new ArgumentException("The end date must be on or after the start date.");
        }
    }

    private static IOrderedEnumerable<SanctionListItem> ApplySorting(
        IEnumerable<SanctionListItem> items,
        SanctionSortField field,
        bool descending) =>
        (field, descending) switch
        {
            (SanctionSortField.StartDate, false) =>
                items.OrderBy(item => item.Sanction.StartDate).ThenBy(item => item.Id),
            (SanctionSortField.StartDate, true) =>
                items.OrderByDescending(item => item.Sanction.StartDate).ThenBy(item => item.Id),
            (SanctionSortField.EndDate, false) =>
                items.OrderBy(item => item.Sanction.EndDate).ThenBy(item => item.Id),
            (SanctionSortField.EndDate, true) =>
                items.OrderByDescending(item => item.Sanction.EndDate).ThenBy(item => item.Id),
            (SanctionSortField.Member, false) =>
                items.OrderBy(item => item.MemberName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (SanctionSortField.Member, true) =>
                items.OrderByDescending(item => item.MemberName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (SanctionSortField.Status, false) =>
                items.OrderBy(item => item.Status).ThenBy(item => item.Id),
            (SanctionSortField.Status, true) =>
                items.OrderByDescending(item => item.Status).ThenBy(item => item.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
}
