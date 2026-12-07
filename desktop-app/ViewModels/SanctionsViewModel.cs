using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class SanctionsViewModel : ViewModelBase
{
    private readonly ISanctionService _sanctionService;
    private readonly ISanctionDialogService _dialogService;
    private readonly ISearchStateService _searchStateService;
    private readonly IUserFacingErrorReporter _errorReporter;
    private readonly DispatcherTimer _searchTimer;
    private CancellationTokenSource? _loadCancellation;
    private string _searchText = string.Empty;
    private SanctionStatus? _selectedStatus;
    private DateTime? _startFrom;
    private DateTime? _startThrough;
    private SanctionListItem? _selectedSanction;
    private SanctionSortField _sortField = SanctionSortField.StartDate;
    private bool _sortDescending = true;
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _totalCount;
    private int _totalPages = 1;
    private bool _isLoading;
    private string? _feedbackMessage;
    private bool _isFeedbackError;
    private bool _suspendFilterReload;

    public SanctionsViewModel(
        ISanctionService sanctionService,
        ISanctionDialogService dialogService,
        ISearchStateService searchStateService,
        IUserFacingErrorReporter errorReporter)
    {
        _sanctionService = sanctionService ?? throw new ArgumentNullException(nameof(sanctionService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _searchStateService = searchStateService ?? throw new ArgumentNullException(nameof(searchStateService));
        _errorReporter = errorReporter ?? throw new ArgumentNullException(nameof(errorReporter));
        Title = "Sanctions";

        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(275) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            _ = LoadSanctionsAsync();
        };
        _searchStateService.Changed += OnSharedSearchChanged;

        LoadCommand = new AsyncRelayCommand(InitializeAsync, errorReporter: _errorReporter);
        ViewDetailsCommand = new AsyncRelayCommand<SanctionListItem>(
            ViewSanctionDetailsAsync,
            errorReporter: _errorReporter);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        PreviousPageCommand = new RelayCommand(GoToPreviousPage, () => CanGoPreviousPage);
        NextPageCommand = new RelayCommand(GoToNextPage, () => CanGoNextPage);
        DismissFeedbackCommand = new RelayCommand(() => FeedbackMessage = null);
    }

    public ObservableCollection<SanctionListItem> Sanctions { get; } = [];
    public IReadOnlyList<int> PageSizeOptions { get; } = [8, 10, 15, 25];
    public IReadOnlyList<SanctionFilterOption<SanctionStatus?>> StatusOptions { get; } =
    [
        new("All Statuses", null),
        new("Active", SanctionStatus.Active),
        new("Expired", SanctionStatus.Expired),
        new("Cancelled", SanctionStatus.Cancelled)
    ];

    public ICommand LoadCommand { get; }
    public ICommand ViewDetailsCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand PreviousPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public ICommand DismissFeedbackCommand { get; }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
                OnPropertyChanged(nameof(ShowEmptyState));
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
            if (!_suspendFilterReload)
                ScheduleSearch();
        }
    }

    public SanctionStatus? SelectedStatus
    {
        get => _selectedStatus;
        set
        {
            if (!SetProperty(ref _selectedStatus, value))
                return;
            _currentPage = 1;
            OnPropertyChanged(nameof(HasActiveFilters));
            ReloadIfValidFilters();
        }
    }

    public DateTime? StartFrom
    {
        get => _startFrom;
        set
        {
            if (!SetProperty(ref _startFrom, value))
                return;
            _currentPage = 1;
            OnPropertyChanged(nameof(HasActiveFilters));
            ReloadIfValidFilters();
        }
    }

    public DateTime? StartThrough
    {
        get => _startThrough;
        set
        {
            if (!SetProperty(ref _startThrough, value))
                return;
            _currentPage = 1;
            OnPropertyChanged(nameof(HasActiveFilters));
            ReloadIfValidFilters();
        }
    }

    public SanctionListItem? SelectedSanction
    {
        get => _selectedSanction;
        set => SetProperty(ref _selectedSanction, value);
    }

    public bool HasSanctions => Sanctions.Count > 0;
    public bool ShowEmptyState => !IsLoading && !HasSanctions;
    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) ||
        SelectedStatus.HasValue ||
        StartFrom.HasValue ||
        StartThrough.HasValue;
    public bool CanGoPreviousPage => CurrentPage > 1;
    public bool CanGoNextPage => CurrentPage < TotalPages;
    public string SanctionCountSummary => TotalCount == 1
        ? "1 sanction found"
        : $"{TotalCount.ToString("N0", CultureInfo.GetCultureInfo("en-US"))} sanctions found";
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
            _ = LoadSanctionsAsync();
        }
    }

    public int TotalCount
    {
        get => _totalCount;
        private set
        {
            if (SetProperty(ref _totalCount, value))
                OnPropertyChanged(nameof(SanctionCountSummary));
        }
    }

    public int TotalPages
    {
        get => _totalPages;
        private set
        {
            if (!SetProperty(ref _totalPages, value))
                return;
            OnPropertyChanged(nameof(PaginationSummary));
            PreviousPageCommand.NotifyCanExecuteChanged();
            NextPageCommand.NotifyCanExecuteChanged();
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

    public Task InitializeAsync() => LoadSanctionsAsync();

    public override void OnSearchQueryChanged(string query)
    {
        var next = query ?? string.Empty;
        if (!string.Equals(_searchText, next, StringComparison.Ordinal))
            SearchText = next;
    }

    public async Task LoadSanctionsAsync(CancellationToken cancellationToken = default)
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cts = _loadCancellation;

        try
        {
            if (!AreDateFiltersValid())
            {
                IsLoading = false;
                ShowFeedback("The end date must be on or after the start date.", true);
                return;
            }

            IsLoading = true;
            var result = await _sanctionService.GetSanctionsAsync(new SanctionQuery
            {
                SearchText = SearchText,
                Status = SelectedStatus,
                StartFrom = StartFrom,
                StartThrough = StartThrough,
                SortField = _sortField,
                SortDescending = _sortDescending,
                Page = CurrentPage,
                PageSize = PageSize
            }, cts.Token);

            if (cts.IsCancellationRequested || !ReferenceEquals(_loadCancellation, cts))
                return;

            Sanctions.Clear();
            foreach (var sanction in result.Items)
                Sanctions.Add(sanction);
            OnPropertyChanged(nameof(HasSanctions));
            OnPropertyChanged(nameof(ShowEmptyState));
            TotalCount = result.TotalCount;
            TotalPages = result.TotalPages;
            CurrentPage = result.Page;
            SelectedSanction = Sanctions.FirstOrDefault(
                sanction => sanction.Id == SelectedSanction?.Id) ?? Sanctions.FirstOrDefault();
            FeedbackMessage = null;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not load sanctions. Please try again.", true);
            _errorReporter.Report(ex);
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cts))
                IsLoading = false;
        }
    }

    public Task ApplySortingAsync(SanctionSortField field, bool descending)
    {
        if (!Enum.IsDefined(field))
            throw new ArgumentOutOfRangeException(nameof(field));
        _searchTimer.Stop();
        _sortField = field;
        _sortDescending = descending;
        _currentPage = 1;
        return LoadSanctionsAsync();
    }

    public async Task ViewSanctionDetailsAsync(SanctionListItem? sanction)
    {
        if (sanction is null)
            return;

        try
        {
            var latest = await _sanctionService.GetSanctionByIdAsync(sanction.Id) ?? sanction;
            await _dialogService.ShowSanctionDetailsAsync(latest);
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not open sanction details. Please try again.", true);
            _errorReporter.Report(ex);
        }
    }

    private void ClearFilters()
    {
        _searchTimer.Stop();
        _suspendFilterReload = true;
        SearchText = string.Empty;
        SelectedStatus = null;
        StartFrom = null;
        StartThrough = null;
        _suspendFilterReload = false;
        _currentPage = 1;
        _ = LoadSanctionsAsync();
    }

    private void GoToPreviousPage()
    {
        if (!CanGoPreviousPage)
            return;
        CurrentPage--;
        _ = LoadSanctionsAsync();
    }

    private void GoToNextPage()
    {
        if (!CanGoNextPage)
            return;
        CurrentPage++;
        _ = LoadSanctionsAsync();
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

    private bool AreDateFiltersValid() =>
        !StartFrom.HasValue ||
        !StartThrough.HasValue ||
        StartFrom.Value.Date <= StartThrough.Value.Date;

    private void ReloadIfValidFilters()
    {
        if (_suspendFilterReload)
            return;
        _searchTimer.Stop();
        if (!AreDateFiltersValid())
        {
            _loadCancellation?.Cancel();
            IsLoading = false;
            ShowFeedback("The end date must be on or after the start date.", true);
            return;
        }
        _ = LoadSanctionsAsync();
    }

    private void ShowFeedback(string message, bool isError)
    {
        IsFeedbackError = isError;
        FeedbackMessage = message;
    }
}
