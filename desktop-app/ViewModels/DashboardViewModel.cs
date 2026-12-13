using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class DashboardViewModel : ViewModelBase
{
    private readonly IDashboardService _dashboardService;
    private Action<NavigationSection> _navigateAction;
    private readonly List<RecentLoanItem> _allRecentLoans = [];

    private bool _isLoading;
    private string _searchQuery = string.Empty;
    private string _selectedStatusFilter = "All";
    private string _lastUpdatedLabel = "Updating...";
    private string _loanFilterSummary = string.Empty;
    private string? _recentActivityMessage;
    private string? _statusMessage;

    public DashboardViewModel(
        IDashboardService dashboardService,
        IUserFacingErrorReporter errorReporter)
    {
        _dashboardService = dashboardService ?? throw new ArgumentNullException(nameof(dashboardService));
        _navigateAction = _ => { };

        Title = "Dashboard";

        RefreshCommand = new AsyncRelayCommand(LoadAsync, errorReporter: errorReporter);
        SetLoanStatusFilterCommand = new RelayCommand<string>(SetLoanStatusFilter);
        NavigateToSectionCommand = new RelayCommand<NavigationSection>(section => _navigateAction(section));
    }

    /// <summary>Raised after dashboard figures load, so other views can reuse them without new requests.</summary>
    public event Action<DashboardSummary>? SummaryLoaded;

    public ObservableCollection<KpiCardModel> KpiCards { get; } = [];
    public ObservableCollection<RecentLoanItem> FilteredRecentLoans { get; } = [];
    public ObservableCollection<LibraryNotice> Notices { get; } = [];
    public ObservableCollection<ActivityLogItem> RecentActivities { get; } = [];

    public IReadOnlyList<string> LoanStatusFilters { get; } =
        ["All", "Active", "Due Soon", "Overdue", "Returned"];

    public ICommand RefreshCommand { get; }
    public ICommand SetLoanStatusFilterCommand { get; }
    public ICommand NavigateToSectionCommand { get; }
    public void ConfigureNavigation(Action<NavigationSection> navigateAction)
    {
        _navigateAction = navigateAction ?? throw new ArgumentNullException(nameof(navigateAction));
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public string SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        private set => SetProperty(ref _selectedStatusFilter, value);
    }

    public string LastUpdatedLabel
    {
        get => _lastUpdatedLabel;
        private set => SetProperty(ref _lastUpdatedLabel, value);
    }

    public string LoanFilterSummary
    {
        get => _loanFilterSummary;
        private set => SetProperty(ref _loanFilterSummary, value);
    }

    public bool HasFilteredLoans => FilteredRecentLoans.Count > 0;

    /// <summary>Shown in the Recent Activity panel when the data source does not record activity.</summary>
    public string? RecentActivityMessage
    {
        get => _recentActivityMessage;
        private set
        {
            if (SetProperty(ref _recentActivityMessage, value))
                OnPropertyChanged(nameof(HasRecentActivityMessage));
        }
    }

    public bool HasRecentActivityMessage => !string.IsNullOrWhiteSpace(RecentActivityMessage);

    /// <summary>Shown under the header when the dashboard cannot be loaded for the current user.</summary>
    public string? StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
                OnPropertyChanged(nameof(HasStatusMessage));
        }
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public async Task LoadAsync()
    {
        if (IsLoading) return;

        try
        {
            IsLoading = true;
            var data = await _dashboardService.GetDashboardDataAsync();

            BuildKpiCards(data.Summary);
            SummaryLoaded?.Invoke(data.Summary);

            _allRecentLoans.Clear();
            _allRecentLoans.AddRange(data.RecentLoans);
            ApplyLoanFilters();

            Notices.Clear();
            foreach (var notice in data.Notices)
            {
                Notices.Add(notice);
            }

            RecentActivities.Clear();
            foreach (var activity in data.RecentActivities)
            {
                RecentActivities.Add(activity);
            }

            RecentActivityMessage = data.RecentActivities.Count == 0
                ? data.RecentActivityUnavailableMessage
                : null;
            StatusMessage = null;
            LastUpdatedLabel = $"Last updated: {data.LastUpdatedAt:HH:mm:ss}";
        }
        catch (UnauthorizedAccessException ex)
        {
            StatusMessage = ex.Message;
            LastUpdatedLabel = "Not available";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public override void OnSearchQueryChanged(string query)
    {
        _searchQuery = query?.Trim() ?? string.Empty;
        ApplyLoanFilters();
    }

    private void SetLoanStatusFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return;
        SelectedStatusFilter = filter;
        ApplyLoanFilters();
    }

    private void BuildKpiCards(DashboardSummary summary)
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        var availabilityRatio = summary.TotalCopies > 0
            ? (double)summary.AvailableCopies / summary.TotalCopies * 100.0
            : 0.0;

        KpiCards.Clear();
        KpiCards.Add(new KpiCardModel
        {
            Title = "Total Books",
            Value = summary.TotalBooks.ToString("N0", culture),
            Subtitle = "Unique titles in the catalog",
            TrendText = summary.BooksAddedThisMonth is { } added
                ? $"+{added.ToString("N0", culture)} this month"
                : "Monthly additions unavailable",
            IconKey = "IconCatalog",
            Accent = KpiAccent.Primary,
            TargetSection = NavigationSection.Catalog
        });

        KpiCards.Add(new KpiCardModel
        {
            Title = "Total Copies",
            Value = summary.TotalCopies.ToString("N0", culture),
            Subtitle = "Physical copies inventoried",
            TrendText = summary.UnderRepairCopies is { } underRepair
                ? $"{underRepair.ToString("N0", culture)} in repair"
                : "Repair count unavailable",
            IconKey = "IconCopies",
            Accent = KpiAccent.Info,
            TargetSection = NavigationSection.Copies
        });

        KpiCards.Add(new KpiCardModel
        {
            Title = "Available Copies",
            Value = summary.AvailableCopies.ToString("N0", culture),
            Subtitle = "Ready for immediate loan",
            TrendText = $"{availabilityRatio:0.0}% of collection",
            IconKey = "IconAvailable",
            Accent = KpiAccent.Success,
            TargetSection = NavigationSection.Copies
        });

        KpiCards.Add(new KpiCardModel
        {
            Title = "Active Loans",
            Value = summary.ActiveLoans.ToString("N0", culture),
            Subtitle = "Currently in circulation",
            TrendText = summary.LoansDueToday is { } dueToday
                ? $"{dueToday.ToString("N0", culture)} due today"
                : "Due-today count unavailable",
            IconKey = "IconLoans",
            Accent = KpiAccent.Neutral,
            TargetSection = NavigationSection.Loans
        });

        KpiCards.Add(new KpiCardModel
        {
            Title = "Overdue Loans",
            Value = summary.OverdueLoans.ToString("N0", culture),
            Subtitle = "Awaiting return",
            TrendText = summary.OverdueLoans > 0 ? "Action required" : "No action required",
            IconKey = "IconOverdue",
            Accent = KpiAccent.Danger,
            TargetSection = NavigationSection.Loans
        });

        KpiCards.Add(new KpiCardModel
        {
            Title = "Pending Reservations",
            Value = summary.PendingReservations.ToString("N0", culture),
            Subtitle = "In FIFO queue or awaiting pickup",
            TrendText = $"{summary.ReadyReservations:N0} ready at the counter",
            IconKey = "IconReservations",
            Accent = KpiAccent.Warning,
            TargetSection = NavigationSection.Reservations
        });
    }

    private void ApplyLoanFilters()
    {
        IEnumerable<RecentLoanItem> query = _allRecentLoans;

        query = SelectedStatusFilter switch
        {
            "Active" => query.Where(l => l.Status == LoanVisualStatus.Active),
            "Due Soon" => query.Where(l => l.Status == LoanVisualStatus.DueSoon),
            "Overdue" => query.Where(l => l.Status == LoanVisualStatus.Overdue),
            "Returned" => query.Where(l => l.Status == LoanVisualStatus.Returned),
            _ => query
        };

        if (!string.IsNullOrWhiteSpace(_searchQuery))
        {
            var term = _searchQuery;
            query = query.Where(l =>
                l.MemberName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                l.MemberEmail.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                l.BookTitle.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                l.InventoryCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                l.LoanCode.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        var list = query.ToList();
        FilteredRecentLoans.Clear();
        foreach (var item in list)
        {
            FilteredRecentLoans.Add(item);
        }

        OnPropertyChanged(nameof(HasFilteredLoans));
        LoanFilterSummary = $"Showing {list.Count} of {_allRecentLoans.Count} recent loans";
    }
}
