using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class LoansViewModel : ViewModelBase
{
    private readonly ILoanService _loanService;
    private readonly ILoanDialogService _dialogService;
    private readonly ISearchStateService _searchStateService;
    private readonly IUserFacingErrorReporter _errorReporter;
    private readonly DispatcherTimer _searchTimer;
    private CancellationTokenSource? _loadCancellation;
    private string _searchText = string.Empty;
    private LoanStatus? _selectedStatus;
    private bool _overdueOnly;
    private LoanListItem? _selectedLoan;
    private LoanSortField _sortField = LoanSortField.LoanDate;
    private bool _sortDescending = true;
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _totalCount;
    private int _totalPages = 1;
    private bool _isLoading;
    private string? _feedbackMessage;
    private bool _isFeedbackError;

    public LoansViewModel(
        ILoanService loanService,
        ILoanDialogService dialogService,
        ISearchStateService searchStateService,
        IUserFacingErrorReporter errorReporter)
    {
        _loanService = loanService ?? throw new ArgumentNullException(nameof(loanService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _searchStateService = searchStateService ?? throw new ArgumentNullException(nameof(searchStateService));
        _errorReporter = errorReporter ?? throw new ArgumentNullException(nameof(errorReporter));
        Title = "Loans";

        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(275) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            _ = LoadLoansAsync();
        };
        _searchStateService.Changed += OnSharedSearchChanged;

        LoadCommand = new AsyncRelayCommand(InitializeAsync, errorReporter: _errorReporter);
        NewLoanCommand = new AsyncRelayCommand(CreateLoanAsync, errorReporter: _errorReporter);
        ViewDetailsCommand = new AsyncRelayCommand<LoanListItem>(
            ViewLoanDetailsAsync,
            errorReporter: _errorReporter);
        RegisterReturnCommand = new AsyncRelayCommand<LoanListItem>(
            RegisterReturnAsync,
            loan => loan is not null && loan.Status != LoanStatus.Returned,
            _errorReporter);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        PreviousPageCommand = new RelayCommand(GoToPreviousPage, () => CanGoPreviousPage);
        NextPageCommand = new RelayCommand(GoToNextPage, () => CanGoNextPage);
        DismissFeedbackCommand = new RelayCommand(() => FeedbackMessage = null);
    }

    public ObservableCollection<LoanListItem> Loans { get; } = [];
    public IReadOnlyList<int> PageSizeOptions { get; } = [8, 10, 15, 25];
    public IReadOnlyList<LoanFilterOption<LoanStatus?>> StatusOptions { get; } =
    [
        new("All Statuses", null),
        new("Active", LoanStatus.Active),
        new("Overdue", LoanStatus.Overdue),
        new("Returned", LoanStatus.Returned)
    ];

    /// <summary>Raised after a loan is created, returned or renewed.</summary>
    public event Action? LoansChanged;

    public ICommand LoadCommand { get; }
    public ICommand NewLoanCommand { get; }
    public ICommand ViewDetailsCommand { get; }
    public ICommand RegisterReturnCommand { get; }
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
            if (SetProperty(ref _searchText, normalized))
            {
                _currentPage = 1;
                OnPropertyChanged(nameof(HasActiveFilters));
                _searchStateService.SetQuery(normalized, this);
                ScheduleSearch();
            }
        }
    }

    public LoanStatus? SelectedStatus
    {
        get => _selectedStatus;
        set
        {
            if (SetProperty(ref _selectedStatus, value))
            {
                _currentPage = 1;
                OnPropertyChanged(nameof(HasActiveFilters));
                _searchTimer.Stop();
                _ = LoadLoansAsync();
            }
        }
    }

    public bool OverdueOnly
    {
        get => _overdueOnly;
        set
        {
            if (SetProperty(ref _overdueOnly, value))
            {
                _currentPage = 1;
                OnPropertyChanged(nameof(HasActiveFilters));
                _searchTimer.Stop();
                _ = LoadLoansAsync();
            }
        }
    }

    public LoanListItem? SelectedLoan
    {
        get => _selectedLoan;
        set => SetProperty(ref _selectedLoan, value);
    }

    public bool HasLoans => Loans.Count > 0;
    public bool ShowEmptyState => !IsLoading && !HasLoans;
    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) || SelectedStatus.HasValue || OverdueOnly;
    public bool CanGoPreviousPage => CurrentPage > 1;
    public bool CanGoNextPage => CurrentPage < TotalPages;
    public string LoanCountSummary => TotalCount == 1
        ? "1 loan found"
        : $"{TotalCount.ToString("N0", CultureInfo.GetCultureInfo("en-US"))} loans found";
    public string PaginationSummary => $"Page {CurrentPage} of {TotalPages}";

    public int CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (SetProperty(ref _currentPage, value))
            {
                OnPropertyChanged(nameof(PaginationSummary));
                PreviousPageCommand.NotifyCanExecuteChanged();
                NextPageCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public int PageSize
    {
        get => _pageSize;
        set
        {
            if (value < 1)
                throw new ArgumentOutOfRangeException(nameof(value));
            if (SetProperty(ref _pageSize, value))
            {
                _currentPage = 1;
                _ = LoadLoansAsync();
            }
        }
    }

    public int TotalCount
    {
        get => _totalCount;
        private set
        {
            if (SetProperty(ref _totalCount, value))
                OnPropertyChanged(nameof(LoanCountSummary));
        }
    }

    public int TotalPages
    {
        get => _totalPages;
        private set
        {
            if (SetProperty(ref _totalPages, value))
            {
                OnPropertyChanged(nameof(PaginationSummary));
                PreviousPageCommand.NotifyCanExecuteChanged();
                NextPageCommand.NotifyCanExecuteChanged();
            }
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
        await LoadLoansAsync();
    }

    public override void OnSearchQueryChanged(string query)
    {
        var next = query ?? string.Empty;
        if (!string.Equals(_searchText, next, StringComparison.Ordinal))
            SearchText = next;
    }

    public async Task LoadLoansAsync(CancellationToken cancellationToken = default)
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cts = _loadCancellation;

        try
        {
            IsLoading = true;
            var result = await _loanService.GetLoansAsync(new LoanQuery
            {
                SearchText = SearchText,
                Status = SelectedStatus,
                OverdueOnly = OverdueOnly,
                SortField = _sortField,
                SortDescending = _sortDescending,
                Page = CurrentPage,
                PageSize = PageSize
            }, cts.Token);

            if (cts.IsCancellationRequested || !ReferenceEquals(_loadCancellation, cts))
                return;

            Loans.Clear();
            foreach (var loan in result.Items)
                Loans.Add(loan);
            OnPropertyChanged(nameof(HasLoans));
            OnPropertyChanged(nameof(ShowEmptyState));
            TotalCount = result.TotalCount;
            TotalPages = result.TotalPages;
            CurrentPage = result.Page;
            SelectedLoan = Loans.FirstOrDefault(loan => loan.Id == SelectedLoan?.Id) ??
                           Loans.FirstOrDefault();
            FeedbackMessage = null;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not load loans. Please try again.", true);
            _errorReporter.Report(ex);
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cts))
                IsLoading = false;
        }
    }

    public Task ApplySortingAsync(LoanSortField field, bool descending)
    {
        if (!Enum.IsDefined(field))
            throw new ArgumentOutOfRangeException(nameof(field));
        _searchTimer.Stop();
        _sortField = field;
        _sortDescending = descending;
        _currentPage = 1;
        return LoadLoansAsync();
    }

    public async Task CreateLoanAsync()
    {
        try
        {
            var created = await _dialogService.ShowCreateLoanAsync();
            if (created is null)
                return;
            await LoadLoansAsync();
            LoansChanged?.Invoke();
            ShowFeedback("Loan created successfully.", false);
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not create the loan. Please try again.", true);
            _errorReporter.Report(ex);
        }
    }

    public async Task ViewLoanDetailsAsync(LoanListItem? loan)
    {
        if (loan is null)
            return;

        try
        {
            var latest = await _loanService.GetLoanByIdAsync(loan.Id) ?? loan;
            var action = await _dialogService.ShowLoanDetailsAsync(latest);
            if (action == LoanDetailsAction.ReturnRequested)
                await RegisterReturnAsync(latest);
            else if (action == LoanDetailsAction.RenewRequested)
                await RenewLoanAsync(latest);
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not open loan details. Please try again.", true);
            _errorReporter.Report(ex);
        }
    }

    public async Task RegisterReturnAsync(LoanListItem? loan)
    {
        if (loan is null)
            return;
        if (loan.Status == LoanStatus.Returned)
        {
            ShowFeedback("This loan has already been returned.", true);
            return;
        }

        try
        {
            await _loanService.RegisterReturnAsync(loan.Id);
            await LoadLoansAsync();
            LoansChanged?.Invoke();
            ShowFeedback($"Return registered for copy {loan.InventoryCode}.", false);
        }
        catch (Exception ex) when (
            ex is InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException)
        {
            ShowFeedback(ex.Message, true);
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not register the return. Please try again.", true);
            _errorReporter.Report(ex);
        }
    }

    public async Task RenewLoanAsync(LoanListItem? loan)
    {
        if (loan is null)
            return;
        if (!loan.CanRenew)
        {
            ShowFeedback("Only current, non-overdue loans below the renewal limit can be renewed.", true);
            return;
        }

        try
        {
            var renewed = await _loanService.RenewLoanAsync(loan.Id);
            await LoadLoansAsync();
            LoansChanged?.Invoke();
            ShowFeedback(
                $"Loan renewed. The new due date is {renewed.DueDate.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US"))}.",
                false);
        }
        catch (Exception ex) when (
            ex is InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException)
        {
            ShowFeedback(ex.Message, true);
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not renew the loan. Please try again.", true);
            _errorReporter.Report(ex);
        }
    }

    private void ClearFilters()
    {
        _searchTimer.Stop();
        SearchText = string.Empty;
        SelectedStatus = null;
        OverdueOnly = false;
        _currentPage = 1;
        _ = LoadLoansAsync();
    }

    private void GoToPreviousPage()
    {
        if (!CanGoPreviousPage)
            return;
        CurrentPage--;
        _ = LoadLoansAsync();
    }

    private void GoToNextPage()
    {
        if (!CanGoNextPage)
            return;
        CurrentPage++;
        _ = LoadLoansAsync();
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

    private void ShowFeedback(string message, bool isError)
    {
        IsFeedbackError = isError;
        FeedbackMessage = message;
    }
}
