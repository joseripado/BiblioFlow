using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class ReportsTests
{
    [Fact]
    public async Task CirculationReport_AggregatesLoansAndAppliesDateStatusSearchAndSorting()
    {
        using var provider = CompositionRoot.Build();
        var loanService = provider.GetRequiredService<ILoanService>();
        var reportService = provider.GetRequiredService<IReportService>();
        var loans = await loanService.GetLoansAsync(new LoanQuery { PageSize = int.MaxValue });
        Assert.NotEmpty(loans.Items);
        var fromDate = loans.Items.Min(item => item.LoanDate).Date;
        var throughDate = loans.Items.Max(item => item.LoanDate).Date;

        var report = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Circulation,
            FromDate = fromDate,
            ThroughDate = throughDate,
            PageSize = 100
        });

        Assert.Equal(loans.Items.Count, Metric(report, "Loans"));
        Assert.Equal(loans.Items.Count(item => item.Status == LoanStatus.Overdue),
            Metric(report, "Overdue"));
        Assert.Equal(loans.Items.Count, report.Items.Sum(item => item.PrimaryValue));
        Assert.Equal(loans.Items.Count(item => item.Status == LoanStatus.Overdue),
            report.Items.Sum(item => item.SecondaryValue));

        var overdueReport = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Circulation,
            FromDate = fromDate,
            ThroughDate = throughDate,
            FilterValue = LoanStatus.Overdue.ToString(),
            PageSize = 100
        });
        Assert.Equal(loans.Items.Count(item => item.Status == LoanStatus.Overdue),
            Metric(overdueReport, "Loans"));

        var searched = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Circulation,
            SearchText = loans.Items[0].InventoryCode,
            FromDate = fromDate,
            ThroughDate = throughDate,
            PageSize = 100
        });
        Assert.Contains(searched.Items, item => item.Name == loans.Items[0].BookTitle);

        var sorted = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Circulation,
            FromDate = fromDate,
            ThroughDate = throughDate,
            SortField = ReportSortField.Name,
            SortDescending = false,
            PageSize = 100
        });
        Assert.True(sorted.Items.Zip(sorted.Items.Skip(1),
            (left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase) <= 0)
            .All(isOrdered => isOrdered));
    }

    [Fact]
    public async Task InventoryReport_UsesPhysicalCopiesAndFiltersByStatusAndInventoryCode()
    {
        using var provider = CompositionRoot.Build();
        var copyService = provider.GetRequiredService<ICopyService>();
        var reportService = provider.GetRequiredService<IReportService>();
        var copies = await copyService.GetCopiesAsync();
        Assert.NotEmpty(copies);

        var report = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Inventory,
            PageSize = 1000
        });
        Assert.Equal(copies.Count, Metric(report, "Copies"));
        Assert.Equal(copies.Count(copy => copy.Status == CopyStatus.Available),
            Metric(report, "Available"));
        Assert.Equal(copies.Count, report.Items.Sum(item => item.PrimaryValue));

        var available = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Inventory,
            FilterValue = CopyStatus.Available.ToString(),
            PageSize = 1000
        });
        var expectedAvailable = copies.Count(copy => copy.Status == CopyStatus.Available);
        Assert.Equal(expectedAvailable, Metric(available, "Copies"));
        Assert.Equal(expectedAvailable, available.Items.Sum(item => item.PrimaryValue));

        var target = copies[0];
        var searched = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Inventory,
            SearchText = target.InventoryCode,
            PageSize = 100
        });
        var matchingTitle = Assert.Single(searched.Items);
        Assert.Equal(target.BookTitle, matchingTitle.Name);
        Assert.Equal(1, matchingTitle.PrimaryValue);
    }

    [Fact]
    public async Task ReservationAndSanctionReports_ReflectExistingRecordsAndDateFilters()
    {
        using var provider = CompositionRoot.Build();
        var reservationService = provider.GetRequiredService<IReservationService>();
        var sanctionService = provider.GetRequiredService<ISanctionService>();
        var reportService = provider.GetRequiredService<IReportService>();
        var reservations = await reservationService.GetReservationsAsync(
            new ReservationQuery { PageSize = int.MaxValue });
        var reservationQuery = new ReportQuery
        {
            Type = ReportType.Reservations,
            FromDate = reservations.Items.Count == 0
                ? null
                : reservations.Items.Min(item => item.RequestedAt).Date,
            ThroughDate = reservations.Items.Count == 0
                ? null
                : reservations.Items.Max(item => item.RequestedAt).Date,
            PageSize = 1000
        };
        var reservationReport = await reportService.GetReportAsync(reservationQuery);
        Assert.Equal(reservations.TotalCount, Metric(reservationReport, "Reservations"));
        Assert.Equal(reservations.Items.Count(item =>
                item.Status is ReservationStatus.Pending or ReservationStatus.ReadyForPickup),
            reservationReport.Items.Sum(item => item.SecondaryValue));
        Assert.Equal(reservations.Items.Count,
            reservationReport.Items.Sum(item => item.PrimaryValue));

        var sanctions = await sanctionService.GetSanctionsAsync(
            new SanctionQuery { PageSize = int.MaxValue });
        Assert.NotEmpty(sanctions.Items);
        var sanctionReport = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Sanctions,
            FromDate = sanctions.Items.Min(item => item.Sanction.StartDate).Date,
            ThroughDate = sanctions.Items.Max(item => item.Sanction.StartDate).Date,
            PageSize = 1000
        });
        Assert.Equal(sanctions.TotalCount, Metric(sanctionReport, "Sanctions"));
        Assert.Equal(sanctions.Items.Count(item => item.Status == SanctionStatus.Active),
            Metric(sanctionReport, "Active"));
        Assert.Contains(sanctionReport.Items, item =>
            item.Name == sanctions.Items[0].MemberName);
    }

    [Fact]
    public async Task MemberReport_UsesProfileStatusesRolesCreationDatesAndLoanCounts()
    {
        using var provider = CompositionRoot.Build();
        var memberService = provider.GetRequiredService<IMemberService>();
        var reportService = provider.GetRequiredService<IReportService>();

        var all = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Members,
            FromDate = DateTime.Today.AddYears(-1),
            ThroughDate = DateTime.Today,
            PageSize = 100
        });
        var members = await memberService.GetMembersAsync(new MemberQuery { PageSize = int.MaxValue });
        Assert.Equal(members.TotalCount, Metric(all, "Members"));
        Assert.Equal(members.Items.Count(item => item.Status == ProfileStatus.Active),
            Metric(all, "Active"));
        Assert.Equal(members.Items.Count(item => item.Status == ProfileStatus.Sanctioned),
            Metric(all, "Sanctioned"));

        var memberRoleReport = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Members,
            FilterValue = $"role:{ProfileRole.Member}",
            PageSize = 100
        });
        Assert.Equal(members.Items.Count(item => item.Role == ProfileRole.Member),
            Metric(memberRoleReport, "Members"));

        var target = members.Items[0];
        var search = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Members,
            SearchText = target.Email ?? target.FullName,
            PageSize = 100
        });
        Assert.Contains(search.Items, item => item.Id == target.Id);
    }

    [Fact]
    public async Task ReportService_RejectsInvalidDateRangesAndUnsupportedSnapshotDates()
    {
        using var provider = CompositionRoot.Build();
        var reportService = provider.GetRequiredService<IReportService>();

        await Assert.ThrowsAsync<ArgumentException>(() => reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Circulation,
            FromDate = DateTime.Today,
            ThroughDate = DateTime.Today.AddDays(-1)
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Inventory,
            FromDate = DateTime.Today.AddDays(-7)
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Members,
            FilterValue = "unknown"
        }));
    }

    [Fact]
    public async Task ReportService_PaginatesSortedResultsAndTreatsNullSearchAsEmpty()
    {
        using var provider = CompositionRoot.Build();
        var reportService = provider.GetRequiredService<IReportService>();

        var firstPage = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Members,
            SearchText = null!,
            SortField = ReportSortField.Name,
            SortDescending = false,
            Page = 1,
            PageSize = 2,
            FromDate = DateTime.Today.AddYears(-1),
            ThroughDate = DateTime.Today
        });
        var secondPage = await reportService.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Members,
            SearchText = null!,
            SortField = ReportSortField.Name,
            SortDescending = false,
            Page = 2,
            PageSize = 2,
            FromDate = DateTime.Today.AddYears(-1),
            ThroughDate = DateTime.Today
        });

        Assert.Equal(2, firstPage.Items.Count);
        Assert.Equal(2, secondPage.Items.Count);
        Assert.True(firstPage.TotalPages > 1);
        Assert.Equal(2, secondPage.Page);
        Assert.DoesNotContain(firstPage.Items, first => secondPage.Items.Any(second => second.Id == first.Id));
        Assert.True(firstPage.Items.Zip(firstPage.Items.Skip(1),
            (left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase) <= 0)
            .All(isOrdered => isOrdered));
    }

    [Fact]
    public async Task CompositionRoot_RegistersAndNavigatesToReportsModule()
    {
        using var provider = CompositionRoot.Build();
        var mainViewModel = provider.GetRequiredService<MainWindowViewModel>();

        mainViewModel.NavigateTo(NavigationSection.Reports);

        var reportsViewModel = Assert.IsType<ReportsViewModel>(mainViewModel.CurrentViewModel);
        Assert.NotNull(provider.GetRequiredService<IReportService>());

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (reportsViewModel.CurrentReport is null && DateTime.UtcNow < deadline)
            await Task.Delay(10);

        Assert.NotNull(reportsViewModel.CurrentReport);
        Assert.Equal(ReportType.Circulation, reportsViewModel.CurrentReport.Type);
    }

    private static int Metric(ReportResult report, string label) =>
        Assert.Single(report.Metrics, metric => metric.Label == label).Value;
}
