using System.IO;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services.Mock;

public sealed class MockReportService(
    IBookService bookService,
    ICopyService copyService,
    ILoanService loanService,
    IMemberService memberService,
    IReservationService reservationService,
    ISanctionService sanctionService,
    IUserSessionService userSessionService) : IReportService
{
    public async Task<ReportResult> GetReportAsync(
        ReportQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateQuery(query);
        EnsureCanViewReports();
        cancellationToken.ThrowIfCancellationRequested();

        return query.Type switch
        {
            ReportType.Circulation => await GetCirculationReportAsync(query, cancellationToken),
            ReportType.Inventory => await GetInventoryReportAsync(query, cancellationToken),
            ReportType.Reservations => await GetReservationReportAsync(query, cancellationToken),
            ReportType.Sanctions => await GetSanctionReportAsync(query, cancellationToken),
            ReportType.Members => await GetMemberReportAsync(query, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(query.Type), "Select a valid report.")
        };
    }

    private async Task<ReportResult> GetCirculationReportAsync(
        ReportQuery query,
        CancellationToken cancellationToken)
    {
        var result = await loanService.GetLoansAsync(new LoanQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);
        IEnumerable<LoanListItem> filtered = result.Items
            .Where(item => IsWithinRange(item.LoanDate, query));

        if (query.FilterValue is not null)
            filtered = filtered.Where(item => item.Status.ToString() == query.FilterValue);
        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var search = query.SearchText?.Trim() ?? string.Empty;
            filtered = filtered.Where(item =>
                Contains(item.BookTitle, search) ||
                Contains(item.Copy.BookIsbn, search) ||
                Contains(item.MemberName, search) ||
                Contains(item.MemberEmail, search) ||
                Contains(item.InventoryCode, search));
        }

        var loans = filtered.ToArray();
        var rows = loans
            .GroupBy(item => item.Copy.BookId)
            .Select(group =>
            {
                var latest = group.MaxBy(item => item.LoanDate)!;
                var overdue = group.Count(item => item.Status == LoanStatus.Overdue);
                var active = group.Count(item => item.Status == LoanStatus.Active);
                var returned = group.Count(item => item.Status == LoanStatus.Returned);
                return new ReportRow
                {
                    Id = group.Key,
                    Name = latest.BookTitle,
                    Details = $"ISBN {latest.Copy.BookIsbn}",
                    ActivityDate = new DateTimeOffset(latest.LoanDate),
                    Status = $"{active} active · {overdue} overdue · {returned} returned",
                    PrimaryValue = group.Count(),
                    SecondaryValue = overdue
                };
            });

        return CreateResult(
            query,
            "Circulation by Title",
            "Loan counts grouped by catalog title and loan date.",
            ReportCatalog.GetSearchPlaceholder(query.Type),
            "BOOK TITLE",
            "ISBN",
            "LATEST LOAN",
            "LOAN STATUS MIX",
            "LOANS",
            "OVERDUE",
            ReportCatalog.GetFilters(query.Type),
            [
                new("Loans", loans.Length),
                new("Active", loans.Count(item => item.Status == LoanStatus.Active)),
                new("Overdue", loans.Count(item => item.Status == LoanStatus.Overdue)),
                new("Returned", loans.Count(item => item.Status == LoanStatus.Returned))
            ],
            rows,
            cancellationToken);
    }

    private async Task<ReportResult> GetInventoryReportAsync(
        ReportQuery query,
        CancellationToken cancellationToken)
    {
        var booksTask = bookService.GetBooksAsync(new BookQuery
        {
            Page = 1,
            PageSize = int.MaxValue,
            SortField = BookSortField.Title
        }, cancellationToken);
        var copiesTask = copyService.GetCopiesAsync(cancellationToken);
        await Task.WhenAll(booksTask, copiesTask);
        var books = booksTask.Result.Items;
        var copies = copiesTask.Result;
        var bookIds = books.Select(book => book.Id).ToHashSet();
        var orphanCopy = copies.FirstOrDefault(copy => !bookIds.Contains(copy.BookId));
        if (orphanCopy is not null)
        {
            throw new InvalidDataException(
                $"Physical copy {orphanCopy.Id} references a missing catalog title.");
        }
        var search = query.SearchText.Trim();
        var selectedStatus = query.FilterValue;

        var rows = new List<ReportRow>();
        var includedCopies = new List<BookCopy>();
        foreach (var book in books)
        {
            var titleMatches = string.IsNullOrEmpty(search) ||
                               Contains(book.Title, search) ||
                               Contains(book.Authors, search) ||
                               Contains(book.Isbn, search) ||
                               Contains(book.CategoryName, search);
            var bookCopies = copies.Where(copy => copy.BookId == book.Id);
            if (selectedStatus is not null)
                bookCopies = bookCopies.Where(copy => copy.Status.ToString() == selectedStatus);
            if (!string.IsNullOrEmpty(search) && !titleMatches)
            {
                bookCopies = bookCopies.Where(copy =>
                    Contains(copy.InventoryCode, search) ||
                    Contains(copy.Location, search));
            }

            var matchingCopies = bookCopies.ToArray();
            if (matchingCopies.Length == 0 && (selectedStatus is not null || !titleMatches))
                continue;

            includedCopies.AddRange(matchingCopies);
            var statusSummary = string.Join(" · ",
                Enum.GetValues<CopyStatus>()
                    .Select(status =>
                        $"{matchingCopies.Count(copy => copy.Status == status)} {ReportCatalog.GetCopyStatusLabel(status)}"));
            rows.Add(new ReportRow
            {
                Id = book.Id,
                Name = book.Title,
                Details = $"{book.CategoryName} · ISBN {book.Isbn}",
                Status = statusSummary,
                PrimaryValue = matchingCopies.Length,
                SecondaryValue = matchingCopies.Count(copy => copy.Status == CopyStatus.Available)
            });
        }

        return CreateResult(
            query,
            "Collection Inventory",
            "Current physical-copy counts grouped by catalog title. This is a snapshot, not a date-range report.",
            ReportCatalog.GetSearchPlaceholder(query.Type),
            "BOOK TITLE",
            "CATEGORY / ISBN",
            "SNAPSHOT",
            "COPY STATUS MIX",
            "COPIES",
            "AVAILABLE",
            ReportCatalog.GetFilters(query.Type),
            [
                new("Copies", includedCopies.Count),
                new("Available", includedCopies.Count(copy => copy.Status == CopyStatus.Available)),
                new("On Loan", includedCopies.Count(copy => copy.Status == CopyStatus.OnLoan)),
                new("Reserved", includedCopies.Count(copy => copy.Status == CopyStatus.Reserved)),
                new("Under Repair", includedCopies.Count(copy => copy.Status == CopyStatus.UnderRepair)),
                new("Withdrawn", includedCopies.Count(copy => copy.Status == CopyStatus.Withdrawn))
            ],
            rows,
            cancellationToken);
    }

    private async Task<ReportResult> GetReservationReportAsync(
        ReportQuery query,
        CancellationToken cancellationToken)
    {
        var result = await reservationService.GetReservationsAsync(new ReservationQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);
        IEnumerable<ReservationListItem> filtered = result.Items
            .Where(item => IsWithinRange(item.RequestedAt, query));

        if (query.FilterValue is not null)
            filtered = filtered.Where(item => item.Status.ToString() == query.FilterValue);
        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var search = query.SearchText.Trim();
            filtered = filtered.Where(item =>
                Contains(item.BookTitle, search) ||
                Contains(item.BookIsbn, search) ||
                Contains(item.MemberName, search) ||
                Contains(item.MemberEmail, search) ||
                Contains(item.InventoryCode, search));
        }

        var reservations = filtered.ToArray();
        var rows = reservations
            .GroupBy(item => item.BookId)
            .Select(group =>
            {
                var latest = group.MaxBy(item => item.RequestedAt)!;
                var pending = group.Count(item => item.Status == ReservationStatus.Pending);
                var ready = group.Count(item => item.Status == ReservationStatus.ReadyForPickup);
                var completed = group.Count(item => item.Status == ReservationStatus.Completed);
                var expired = group.Count(item => item.Status == ReservationStatus.Expired);
                var cancelled = group.Count(item => item.Status == ReservationStatus.Cancelled);
                return new ReportRow
                {
                    Id = group.Key,
                    Name = latest.BookTitle,
                    Details = $"ISBN {latest.BookIsbn}",
                    ActivityDate = latest.RequestedAt,
                    Status = $"{pending} pending · {ready} ready · {completed} completed · {expired} expired · {cancelled} cancelled",
                    PrimaryValue = group.Count(),
                    SecondaryValue = pending + ready
                };
            });

        return CreateResult(
            query,
            "Reservation Activity",
            "Reservation counts grouped by title and request date.",
            ReportCatalog.GetSearchPlaceholder(query.Type),
            "BOOK TITLE",
            "ISBN",
            "LATEST REQUEST",
            "RESERVATION STATUS MIX",
            "RESERVATIONS",
            "ACTIVE QUEUE",
            ReportCatalog.GetFilters(query.Type),
            [
                new("Reservations", reservations.Length),
                new("Pending", reservations.Count(item => item.Status == ReservationStatus.Pending)),
                new("Ready for Pickup", reservations.Count(item => item.Status == ReservationStatus.ReadyForPickup)),
                new("Completed", reservations.Count(item => item.Status == ReservationStatus.Completed)),
                new("Expired", reservations.Count(item => item.Status == ReservationStatus.Expired)),
                new("Cancelled", reservations.Count(item => item.Status == ReservationStatus.Cancelled))
            ],
            rows,
            cancellationToken);
    }

    private async Task<ReportResult> GetSanctionReportAsync(
        ReportQuery query,
        CancellationToken cancellationToken)
    {
        var result = await sanctionService.GetSanctionsAsync(new SanctionQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);
        IEnumerable<SanctionListItem> filtered = result.Items
            .Where(item => IsWithinRange(item.Sanction.StartDate, query));

        if (query.FilterValue is not null)
            filtered = filtered.Where(item => item.Status.ToString() == query.FilterValue);
        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var search = query.SearchText.Trim();
            filtered = filtered.Where(item =>
                Contains(item.MemberName, search) ||
                Contains(item.MemberEmail, search) ||
                Contains(item.BookTitle, search) ||
                Contains(item.InventoryCode, search) ||
                Contains(item.Reason, search));
        }

        var sanctions = filtered.ToArray();
        var rows = sanctions.Select(item => new ReportRow
        {
            Id = item.Id,
            Name = item.MemberName,
            Details = $"{item.Reason} · {item.BookTitle} · {item.InventoryCode}",
            ActivityDate = item.Sanction.StartDate,
            Status = item.StatusLabel,
            PrimaryValue = 1,
            SecondaryValue = (int)Math.Ceiling(
                (item.Sanction.EndDate - item.Sanction.StartDate).TotalDays)
        });

        return CreateResult(
            query,
            "Sanction History",
            "Sanctions generated by late returns, grouped by source record and start date.",
            ReportCatalog.GetSearchPlaceholder(query.Type),
            "MEMBER",
            "REASON / BOOK / COPY",
            "START DATE",
            "SANCTION STATUS",
            "RECORDS",
            "PENALTY DAYS",
            ReportCatalog.GetFilters(query.Type),
            [
                new("Sanctions", sanctions.Length),
                new("Active", sanctions.Count(item => item.Status == SanctionStatus.Active)),
                new("Expired", sanctions.Count(item => item.Status == SanctionStatus.Expired)),
                new("Cancelled", sanctions.Count(item => item.Status == SanctionStatus.Cancelled))
            ],
            rows,
            cancellationToken);
    }

    private async Task<ReportResult> GetMemberReportAsync(
        ReportQuery query,
        CancellationToken cancellationToken)
    {
        await sanctionService.GetSanctionsAsync(new SanctionQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);

        var membersTask = memberService.GetMembersAsync(new MemberQuery
        {
            Page = 1,
            PageSize = int.MaxValue,
            SortField = MemberSortField.FullName
        }, cancellationToken);
        var loansTask = loanService.GetLoansAsync(new LoanQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);
        await Task.WhenAll(membersTask, loansTask);

        IEnumerable<MemberProfile> filtered = membersTask.Result.Items
            .Where(member => IsWithinRange(member.CreatedAt, query));
        if (query.FilterValue is not null)
        {
            var separator = query.FilterValue.IndexOf(':');
            var filterType = query.FilterValue[..separator];
            var filterValue = query.FilterValue[(separator + 1)..];
            filtered = filterType switch
            {
                "status" => filtered.Where(member => member.Status.ToString() == filterValue),
                "role" => filtered.Where(member => member.Role.ToString() == filterValue),
                _ => throw new ArgumentException("Select a valid member report filter.")
            };
        }

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var search = query.SearchText.Trim();
            filtered = filtered.Where(member =>
                Contains(member.FullName, search) ||
                Contains(member.Email, search));
        }

        var members = filtered.ToArray();
        var loansByMember = loansTask.Result.Items
            .GroupBy(item => item.MemberId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var rows = members.Select(member =>
        {
            loansByMember.TryGetValue(member.Id, out var memberLoans);
            memberLoans ??= [];
            var outstandingLoans = memberLoans.Count(item =>
                item.Status is LoanStatus.Active or LoanStatus.Overdue);
            return new ReportRow
            {
                Id = member.Id,
                Name = member.FullName,
                Details = $"{member.RoleLabel} · {member.EmailDisplay}",
                ActivityDate = new DateTimeOffset(member.CreatedAt),
                Status = member.StatusLabel,
                PrimaryValue = memberLoans.Length,
                SecondaryValue = outstandingLoans
            };
        });

        return CreateResult(
            query,
            "Member Accounts",
            "Account status and recorded loan counts by member. Date filters use the profile creation date.",
            ReportCatalog.GetSearchPlaceholder(query.Type),
            "MEMBER",
            "ROLE / EMAIL",
            "MEMBER SINCE",
            "ACCOUNT STATUS",
            "LOANS",
            "OUTSTANDING",
            ReportCatalog.GetFilters(query.Type),
            [
                new("Members", members.Length),
                new("Active", members.Count(member => member.Status == ProfileStatus.Active)),
                new("Sanctioned", members.Count(member => member.Status == ProfileStatus.Sanctioned)),
                new("Deregistered", members.Count(member => member.Status == ProfileStatus.Deregistered))
            ],
            rows,
            cancellationToken);
    }

    private static ReportResult CreateResult(
        ReportQuery query,
        string title,
        string description,
        string searchPlaceholder,
        string nameColumnHeader,
        string detailsColumnHeader,
        string dateColumnHeader,
        string statusColumnHeader,
        string primaryValueColumnHeader,
        string secondaryValueColumnHeader,
        IReadOnlyList<ReportFilterOption> filters,
        IReadOnlyList<ReportMetric> metrics,
        IEnumerable<ReportRow> rows,
        CancellationToken cancellationToken)
    {
        var ordered = ApplySorting(rows, query.SortField, query.SortDescending).ToList();
        var totalCount = ordered.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)query.PageSize));
        var page = Math.Min(query.Page, totalPages);
        cancellationToken.ThrowIfCancellationRequested();

        return new ReportResult
        {
            Type = query.Type,
            Title = title,
            Description = description,
            SearchPlaceholder = searchPlaceholder,
            NameColumnHeader = nameColumnHeader,
            DetailsColumnHeader = detailsColumnHeader,
            DateColumnHeader = dateColumnHeader,
            StatusColumnHeader = statusColumnHeader,
            PrimaryValueColumnHeader = primaryValueColumnHeader,
            SecondaryValueColumnHeader = secondaryValueColumnHeader,
            FilterOptions = filters,
            Metrics = metrics,
            Items = ordered.Skip((page - 1) * query.PageSize).Take(query.PageSize).ToArray(),
            TotalCount = totalCount,
            Page = page,
            PageSize = query.PageSize
        };
    }

    private static IOrderedEnumerable<ReportRow> ApplySorting(
        IEnumerable<ReportRow> rows,
        ReportSortField field,
        bool descending) =>
        (field, descending) switch
        {
            (ReportSortField.Name, false) =>
                rows.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (ReportSortField.Name, true) =>
                rows.OrderByDescending(item => item.Name, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (ReportSortField.ActivityDate, false) =>
                rows.OrderBy(item => item.ActivityDate).ThenBy(item => item.Id),
            (ReportSortField.ActivityDate, true) =>
                rows.OrderByDescending(item => item.ActivityDate).ThenBy(item => item.Id),
            (ReportSortField.Status, false) =>
                rows.OrderBy(item => item.Status, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (ReportSortField.Status, true) =>
                rows.OrderByDescending(item => item.Status, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Id),
            (ReportSortField.PrimaryValue, false) =>
                rows.OrderBy(item => item.PrimaryValue).ThenBy(item => item.Id),
            (ReportSortField.PrimaryValue, true) =>
                rows.OrderByDescending(item => item.PrimaryValue).ThenBy(item => item.Id),
            (ReportSortField.SecondaryValue, false) =>
                rows.OrderBy(item => item.SecondaryValue).ThenBy(item => item.Id),
            (ReportSortField.SecondaryValue, true) =>
                rows.OrderByDescending(item => item.SecondaryValue).ThenBy(item => item.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };

    private static bool IsWithinRange(DateTime date, ReportQuery query) =>
        (!query.FromDate.HasValue || date.Date >= query.FromDate.Value.Date) &&
        (!query.ThroughDate.HasValue || date.Date <= query.ThroughDate.Value.Date);

    private static bool IsWithinRange(DateTimeOffset date, ReportQuery query) =>
        (!query.FromDate.HasValue || date.Date >= query.FromDate.Value.Date) &&
        (!query.ThroughDate.HasValue || date.Date <= query.ThroughDate.Value.Date);

    private static bool Contains(string? value, string search) =>
        value?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false;

    private void EnsureCanViewReports()
    {
        var currentOperator = userSessionService.GetCurrentOperator();
        var isStaffRole = string.Equals(currentOperator.RoleLabel, "Librarian", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(currentOperator.RoleLabel, "Admin", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(currentOperator.RoleLabel, "Administrator", StringComparison.OrdinalIgnoreCase);
        if (currentOperator.Status != ProfileStatus.Active || !isStaffRole)
            throw new UnauthorizedAccessException("Only active library staff can view reports.");
    }

    private static void ValidateQuery(ReportQuery query)
    {
        if (!Enum.IsDefined(query.Type))
            throw new ArgumentOutOfRangeException(nameof(query.Type), "Select a valid report.");
        if (!Enum.IsDefined(query.SortField))
            throw new ArgumentOutOfRangeException(nameof(query.SortField), "Select a valid sort field.");
        if (query.Page < 1)
            throw new ArgumentOutOfRangeException(nameof(query.Page), "Page must be greater than zero.");
        if (query.PageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(query.PageSize), "Page size must be greater than zero.");
        if (query.FromDate.HasValue &&
            query.ThroughDate.HasValue &&
            query.FromDate.Value.Date > query.ThroughDate.Value.Date)
        {
            throw new ArgumentException("The end date must be on or after the start date.");
        }
        if (query.Type == ReportType.Inventory &&
            (query.FromDate.HasValue || query.ThroughDate.HasValue))
        {
            throw new ArgumentException("Date filters are not supported for the current inventory snapshot.");
        }
        if (query.FilterValue is not null &&
            !ReportCatalog.GetFilters(query.Type).Any(option =>
                string.Equals(option.Value, query.FilterValue, StringComparison.Ordinal)))
        {
            throw new ArgumentException("Select a valid report filter.");
        }
    }
}
