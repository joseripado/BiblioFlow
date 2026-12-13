using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class ReportsViewModel : ViewModelBase
{
    private readonly IReportService _reportService;
    private readonly ISearchStateService _searchStateService;
    private readonly IUserFacingErrorReporter _errorReporter;
    private readonly DispatcherTimer _searchTimer;
    private CancellationTokenSource? _loadCancellation;
    private ReportResult? _currentReport;
    private ReportType _selectedReportType = ReportType.Circulation;
    private string? _selectedFilterValue;
    private string _searchText = string.Empty;
    private DateTime? _fromDate = DateTime.Today.AddDays(-30);
    private DateTime? _throughDate = DateTime.Today;
    private ReportSortField _sortField = ReportSortField.PrimaryValue;
    private bool _sortDescending = true;
    private int _currentPage = 1;
    private int _pageSize = 10;
    private bool _isLoading;
    private bool _isInitialized;
    private string? _feedbackMessage;
    private bool _isFeedbackError;
    private bool _suspendFilterReload;

    public ReportsViewModel(
        IReportService reportService,
        ISearchStateService searchStateService,
        IUserFacingErrorReporter errorReporter)
    {
        _reportService = reportService ?? throw new ArgumentNullException(nameof(reportService));
        _searchStateService = searchStateService ?? throw new ArgumentNullException(nameof(searchStateService));
        _errorReporter = errorReporter ?? throw new ArgumentNullException(nameof(errorReporter));
        Title = "Reports";

        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(275) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            _ = LoadReportAsync();
        };
        _searchStateService.Changed += OnSharedSearchChanged;

        LoadCommand = new AsyncRelayCommand(InitializeAsync, errorReporter: _errorReporter);
        RefreshCommand = new AsyncRelayCommand(() => LoadReportAsync(), errorReporter: _errorReporter);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        PreviousPageCommand = new RelayCommand(GoToPreviousPage, () => CanGoPreviousPage);
        NextPageCommand = new RelayCommand(GoToNextPage, () => CanGoNextPage);
        DismissFeedbackCommand = new RelayCommand(() => FeedbackMessage = null);
    }

    public ObservableCollection<ReportRow> Rows { get; } = [];
    public IReadOnlyList<int> PageSizeOptions { get; } = [8, 10, 15, 25];
    public IReadOnlyList<ReportTypeOption> ReportTypes => ReportCatalog.ReportTypes;
    public IReadOnlyList<ReportFilterOption> FilterOptions =>
        CurrentReport?.FilterOptions ?? ReportCatalog.GetFilters(SelectedReportType);

    public ICommand LoadCommand { get; }
    public ICommand RefreshCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand PreviousPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public ICommand DismissFeedbackCommand { get; }

    public ReportResult? CurrentReport
    {
        get => _currentReport;
        private set
        {
            if (!SetProperty(ref _currentReport, value))
                return;
            OnPropertyChanged(nameof(HasRows));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(Metrics));
            OnPropertyChanged(nameof(ReportTitle));
            OnPropertyChanged(nameof(ReportDescription));
            OnPropertyChanged(nameof(SearchPlaceholder));
            OnPropertyChanged(nameof(FilterOptions));
            OnPropertyChanged(nameof(NameColumnHeader));
            OnPropertyChanged(nameof(DetailsColumnHeader));
            OnPropertyChanged(nameof(DateColumnHeader));
            OnPropertyChanged(nameof(StatusColumnHeader));
            OnPropertyChanged(nameof(PrimaryValueColumnHeader));
            OnPropertyChanged(nameof(SecondaryValueColumnHeader));
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(TotalPages));
            OnPropertyChanged(nameof(CountSummary));
            OnPropertyChanged(nameof(PaginationSummary));
            OnPropertyChanged(nameof(CanGoPreviousPage));
            OnPropertyChanged(nameof(CanGoNextPage));
            PreviousPageCommand.NotifyCanExecuteChanged();
            NextPageCommand.NotifyCanExecuteChanged();
        }
    }

    public ReportType SelectedReportType
    {
        get => _selectedReportType;
        set
        {
            if (!Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (!SetProperty(ref _selectedReportType, value))
                return;
            _selectedFilterValue = null;
            _currentPage = 1;
            CurrentReport = null;
            Rows.Clear();
            OnPropertyChanged(nameof(HasRows));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(FilterOptions));
            OnPropertyChanged(nameof(SupportsDateRange));
            OnPropertyChanged(nameof(HasActiveFilters));
            if (_isInitialized)
                _ = LoadReportAsync();
        }
    }

    public string? SelectedFilterValue
    {
        get => _selectedFilterValue;
        set
        {
            if (!SetProperty(ref _selectedFilterValue, value))
                return;
            _currentPage = 1;
            OnPropertyChanged(nameof(HasActiveFilters));
            if (_isInitialized && !_suspendFilterReload)
                _ = LoadReportAsync();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            var normalized = value ?? string.Empty;
            if (!SetProperty(ref _searchText, normalized))
                return;
            _currentPage = 1;
            OnPropertyChanged(nameof(HasActiveFilters));
            _searchStateService.SetQuery(normalized, this);
            if (_isInitialized && !_suspendFilterReload)
                ScheduleSearch();
        }
    }

    public DateTime? FromDate
    {
        get => _fromDate;
        set
        {
            if (!SetProperty(ref _fromDate, value))
                return;
            _currentPage = 1;
            OnPropertyChanged(nameof(HasActiveFilters));
            ReloadIfValidDates();
        }
    }

    public DateTime? ThroughDate
    {
        get => _throughDate;
        set
        {
            if (!SetProperty(ref _throughDate, value))
                return;
            _currentPage = 1;
            OnPropertyChanged(nameof(HasActiveFilters));
            ReloadIfValidDates();
        }
    }

    public bool SupportsDateRange => ReportCatalog.SupportsDateRange(SelectedReportType);
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
                OnPropertyChanged(nameof(ShowEmptyState));
        }
    }

    public bool HasRows => Rows.Count > 0;
    public bool ShowEmptyState => !IsLoading && CurrentReport is not null && !HasRows;
    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) ||
        SelectedFilterValue is not null ||
        (SupportsDateRange &&
         (FromDate?.Date != DateTime.Today.AddDays(-30) || ThroughDate?.Date != DateTime.Today));
    public IReadOnlyList<ReportMetric> Metrics => CurrentReport?.Metrics ?? [];
    public string ReportTitle => CurrentReport?.Title ?? "Reports";
    public string ReportDescription => CurrentReport?.Description ??
                                      "Choose a report to review current library data.";
    public string SearchPlaceholder => CurrentReport?.SearchPlaceholder ??
                                      ReportCatalog.GetSearchPlaceholder(SelectedReportType);
    public string NameColumnHeader => CurrentReport?.NameColumnHeader ?? "ITEM";
    public string DetailsColumnHeader => CurrentReport?.DetailsColumnHeader ?? "DETAILS";
    public string DateColumnHeader => CurrentReport?.DateColumnHeader ?? "ACTIVITY DATE";
    public string StatusColumnHeader => CurrentReport?.StatusColumnHeader ?? "STATUS";
    public string PrimaryValueColumnHeader => CurrentReport?.PrimaryValueColumnHeader ?? "VALUE";
    public string SecondaryValueColumnHeader => CurrentReport?.SecondaryValueColumnHeader ?? "ADDITIONAL";
    public bool CanGoPreviousPage => CurrentPage > 1;
    public bool CanGoNextPage => CurrentPage < TotalPages;
    public int TotalCount => CurrentReport?.TotalCount ?? 0;
    public int TotalPages => CurrentReport?.TotalPages ?? 1;
    public string CountSummary => TotalCount == 1
        ? "1 result"
        : $"{TotalCount.ToString("N0", CultureInfo.GetCultureInfo("en-US"))} results";
    public string PaginationSummary => $"Page {CurrentPage} of {TotalPages}";

    public int CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (!SetProperty(ref _currentPage, value))
                return;
            OnPropertyChanged(nameof(PaginationSummary));
            PreviousPageCommand.NotifyCanExecuteChanged();
            NextPageCommand.NotifyCanExecuteChanged();
        }
    }

    public int PageSize
    {
        get => _pageSize;
        set
        {
            if (value < 1)
                throw new ArgumentOutOfRangeException(nameof(value));
            if (!SetProperty(ref _pageSize, value))
                return;
            _currentPage = 1;
            if (_isInitialized)
                _ = LoadReportAsync();
        }
    }

    public string? FeedbackMessage
    {
        get => _feedbackMessage;
        private set
        {
            if (SetProperty(ref _feedbackMessage, value))
                OnPropertyChanged(nameof(HasFeedback));
        }
    }

    public bool IsFeedbackError
    {
        get => _isFeedbackError;
        private set => SetProperty(ref _isFeedbackError, value);
    }

    public bool HasFeedback => !string.IsNullOrWhiteSpace(FeedbackMessage);

    public async Task InitializeAsync()
    {
        if (_isInitialized)
            return;
        _isInitialized = true;
        await LoadReportAsync();
    }

    public override void OnSearchQueryChanged(string query)
    {
        var next = query ?? string.Empty;
        if (!string.Equals(_searchText, next, StringComparison.Ordinal))
            SearchText = next;
    }

    public async Task LoadReportAsync(CancellationToken cancellationToken = default)
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cts = _loadCancellation;

        try
        {
            if (!AreDatesValid())
            {
                IsLoading = false;
                ShowFeedback("The end date must be on or after the start date.", true);
                return;
            }

            IsLoading = true;
            var result = await _reportService.GetReportAsync(new ReportQuery
            {
                Type = SelectedReportType,
                SearchText = SearchText,
                FilterValue = SelectedFilterValue,
                FromDate = SupportsDateRange ? FromDate : null,
                ThroughDate = SupportsDateRange ? ThroughDate : null,
                SortField = _sortField,
                SortDescending = _sortDescending,
                Page = CurrentPage,
                PageSize = PageSize
            }, cts.Token);

            if (cts.IsCancellationRequested || !ReferenceEquals(_loadCancellation, cts))
                return;

            Rows.Clear();
            foreach (var row in result.Items)
                Rows.Add(row);
            OnPropertyChanged(nameof(HasRows));
            OnPropertyChanged(nameof(ShowEmptyState));
            CurrentReport = result;
            CurrentPage = result.Page;
            FeedbackMessage = null;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            // Expected, user-actionable conditions such as an oversized report or missing permissions.
            ShowFeedback(ex.Message, true);
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not load the report. Please try again.", true);
            _errorReporter.Report(ex);
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cts))
                IsLoading = false;
        }
    }

    public Task ApplySortingAsync(ReportSortField field, bool descending)
    {
        if (!Enum.IsDefined(field))
            throw new ArgumentOutOfRangeException(nameof(field));
        _searchTimer.Stop();
        _sortField = field;
        _sortDescending = descending;
        _currentPage = 1;
        return LoadReportAsync();
    }

    private void ClearFilters()
    {
        _searchTimer.Stop();
        _suspendFilterReload = true;
        SearchText = string.Empty;
        SelectedFilterValue = null;
        FromDate = DateTime.Today.AddDays(-30);
        ThroughDate = DateTime.Today;
        _suspendFilterReload = false;
        _currentPage = 1;
        if (_isInitialized)
            _ = LoadReportAsync();
    }

    private void GoToPreviousPage()
    {
        if (!CanGoPreviousPage)
            return;
        CurrentPage--;
        _ = LoadReportAsync();
    }

    private void GoToNextPage()
    {
        if (!CanGoNextPage)
            return;
        CurrentPage++;
        _ = LoadReportAsync();
    }

    private void ScheduleSearch()
    {
        _searchTimer.Stop();
        _loadCancellation?.Cancel();
        _searchTimer.Start();
    }

    private void OnSharedSearchChanged(string query, object? source)
    {
        if (!ReferenceEquals(source, this) &&
            !string.Equals(_searchText, query, StringComparison.Ordinal))
        {
            SearchText = query;
        }
    }

    private void ReloadIfValidDates()
    {
        if (!_isInitialized || _suspendFilterReload)
            return;
        _searchTimer.Stop();
        if (!AreDatesValid())
        {
            _loadCancellation?.Cancel();
            IsLoading = false;
            ShowFeedback("The end date must be on or after the start date.", true);
            return;
        }
        _ = LoadReportAsync();
    }

    private bool AreDatesValid() =>
        !FromDate.HasValue ||
        !ThroughDate.HasValue ||
        FromDate.Value.Date <= ThroughDate.Value.Date;

    private void ShowFeedback(string message, bool isError)
    {
        IsFeedbackError = isError;
        FeedbackMessage = message;
    }
}
