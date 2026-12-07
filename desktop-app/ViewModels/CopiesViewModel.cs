using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class CopiesViewModel : ViewModelBase
{
    private readonly ICopyService _copyService;
    private readonly ICopyDialogService _dialogService;
    private readonly IBookService _bookService;
    private readonly ISearchStateService _searchStateService;
    private readonly IUserFacingErrorReporter _errorReporter;
    private readonly DispatcherTimer _searchTimer;
    private CancellationTokenSource? _loadCancellation;
    private string _searchText = string.Empty;
    private CopyStatus? _selectedStatus;
    private string? _selectedLocation;
    private BookCopy? _selectedCopy;
    private CopySortField _sortField = CopySortField.InventoryCode;
    private bool _sortDescending;
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _totalCount;
    private int _totalPages = 1;
    private bool _isLoading;
    private string? _feedbackMessage;
    private bool _isFeedbackError;
    private bool _isInitialized;

    public CopiesViewModel(
        ICopyService copyService,
        ICopyDialogService dialogService,
        IBookService bookService,
        ISearchStateService searchStateService,
        IUserFacingErrorReporter errorReporter)
    {
        _copyService = copyService ?? throw new ArgumentNullException(nameof(copyService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _bookService = bookService ?? throw new ArgumentNullException(nameof(bookService));
        _searchStateService = searchStateService ?? throw new ArgumentNullException(nameof(searchStateService));
        _errorReporter = errorReporter ?? throw new ArgumentNullException(nameof(errorReporter));
        _copyService.CopiesChanged += OnCopiesChanged;
        Title = "Copies";

        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(275) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            _ = LoadCopiesAsync();
        };
        _searchStateService.Changed += OnSharedSearchChanged;

        LoadCommand = new AsyncRelayCommand(InitializeAsync, errorReporter: _errorReporter);
        NewCopyCommand = new AsyncRelayCommand(CreateCopyAsync, errorReporter: _errorReporter);
        EditCopyCommand = new AsyncRelayCommand(EditSelectedOrParamAsync, errorReporter: _errorReporter);
        ViewDetailsCommand = new AsyncRelayCommand(ViewSelectedOrParamAsync, errorReporter: _errorReporter);
        DeleteCopyCommand = new AsyncRelayCommand(DeleteSelectedOrParamAsync, errorReporter: _errorReporter);
        EditRowCommand = new AsyncRelayCommand<BookCopy>(EditCopyAsync, errorReporter: _errorReporter);
        ViewRowDetailsCommand = new AsyncRelayCommand<BookCopy>(ViewCopyDetailsAsync, errorReporter: _errorReporter);
        DeleteRowCommand = new AsyncRelayCommand<BookCopy>(DeleteCopyAsync, errorReporter: _errorReporter);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        PreviousPageCommand = new RelayCommand(GoToPreviousPage, () => CanGoPreviousPage);
        NextPageCommand = new RelayCommand(GoToNextPage, () => CanGoNextPage);
        DismissFeedbackCommand = new RelayCommand(() => FeedbackMessage = null);
    }

    public ObservableCollection<BookCopy> Copies { get; } = [];
    public ObservableCollection<string> Locations { get; } = [];
    public IReadOnlyList<int> PageSizeOptions { get; } = [8, 10, 15, 25];
    public IReadOnlyList<CopyStatus?> StatusOptions { get; } =
    [
        null,
        CopyStatus.Available,
        CopyStatus.OnLoan,
        CopyStatus.Reserved,
        CopyStatus.UnderRepair,
        CopyStatus.Withdrawn
    ];

    public ICommand LoadCommand { get; }
    public ICommand NewCopyCommand { get; }
    public ICommand EditCopyCommand { get; }
    public ICommand ViewDetailsCommand { get; }
    public ICommand DeleteCopyCommand { get; }
    public ICommand EditRowCommand { get; }
    public ICommand ViewRowDetailsCommand { get; }
    public ICommand DeleteRowCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand PreviousPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public ICommand DismissFeedbackCommand { get; }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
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

    public CopyStatus? SelectedStatus
    {
        get => _selectedStatus;
        set
        {
            if (SetProperty(ref _selectedStatus, value))
            {
                _currentPage = 1;
                OnPropertyChanged(nameof(HasActiveFilters));
                _searchTimer.Stop();
                _ = LoadCopiesAsync();
            }
        }
    }

    public string? SelectedLocation
    {
        get => _selectedLocation;
        set
        {
            if (SetProperty(ref _selectedLocation, value))
            {
                _currentPage = 1;
                OnPropertyChanged(nameof(HasActiveFilters));
                _searchTimer.Stop();
                _ = LoadCopiesAsync();
            }
        }
    }

    public BookCopy? SelectedCopy
    {
        get => _selectedCopy;
        set
        {
            if (SetProperty(ref _selectedCopy, value))
                OnPropertyChanged(nameof(HasSelectedCopy));
        }
    }

    public bool HasSelectedCopy => SelectedCopy is not null;
    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) || SelectedStatus.HasValue ||
        !string.IsNullOrWhiteSpace(SelectedLocation);
    public bool HasBooks => Copies.Count > 0;
    public bool CanGoPreviousPage => CurrentPage > 1;
    public bool CanGoNextPage => CurrentPage < TotalPages;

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
            if (SetProperty(ref _pageSize, value))
            {
                _currentPage = 1;
                _ = LoadCopiesAsync();
            }
        }
    }

    public int TotalCount
    {
        get => _totalCount;
        private set
        {
            if (SetProperty(ref _totalCount, value))
            {
                OnPropertyChanged(nameof(HasBooks));
                OnPropertyChanged(nameof(CopyCountSummary));
            }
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

    public string CopyCountSummary => TotalCount == 1
        ? "1 copy found"
        : $"{TotalCount.ToString("N0", CultureInfo.GetCultureInfo("en-US"))} copies found";
    public string PaginationSummary => $"Page {CurrentPage} of {TotalPages}";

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
        if (!_isInitialized)
        {
            var locations = await _copyService.GetLocationsAsync();
            Locations.Clear();
            Locations.Add("All Locations");
            foreach (var location in locations)
                Locations.Add(location);
            _isInitialized = true;
        }
        await LoadCopiesAsync();
    }

    public async Task LoadCopiesAsync(CancellationToken cancellationToken = default)
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cts = _loadCancellation;
        var token = cts.Token;

        try
        {
            IsLoading = true;
            var location = string.Equals(_selectedLocation, "All Locations", StringComparison.OrdinalIgnoreCase)
                ? null
                : _selectedLocation;
            var result = await _copyService.GetCopiesAsync(new CopyQuery
            {
                SearchText = SearchText,
                Status = SelectedStatus,
                Location = location,
                SortField = _sortField,
                SortDescending = _sortDescending,
                Page = CurrentPage,
                PageSize = PageSize
            }, token);

            if (token.IsCancellationRequested || !ReferenceEquals(_loadCancellation, cts))
                return;

            Copies.Clear();
            foreach (var copy in result.Items)
                Copies.Add(copy);
            TotalCount = result.TotalCount;
            TotalPages = result.TotalPages;
            CurrentPage = result.Page;
            SelectedCopy = Copies.FirstOrDefault(copy => copy.Id == SelectedCopy?.Id) ??
                           Copies.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ShowFeedback($"Could not load physical copies: {ex.Message}", true);
            _errorReporter.Report(ex);
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cts))
                IsLoading = false;
        }
    }

    public override void OnSearchQueryChanged(string query)
    {
        var next = query ?? string.Empty;
        if (!string.Equals(_searchText, next, StringComparison.Ordinal))
            SearchText = next;
    }

    public Task ApplySortingAsync(CopySortField field, bool descending)
    {
        _searchTimer.Stop();
        _sortField = field;
        _sortDescending = descending;
        _currentPage = 1;
        return LoadCopiesAsync();
    }

    public async Task CreateCopyAsync()
    {
        var books = await _bookService.GetBooksAsync(new BookQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        });
        var created = await _dialogService.ShowCopyEditorAsync(
            null,
            books.Items,
            _copyService);
        if (created is null)
            return;
        await RefreshAfterMutationAsync();
        ShowFeedback($"Copy \"{created.InventoryCode}\" created successfully.", false);
    }

    public async Task EditCopyAsync(BookCopy? copy)
    {
        if (copy is null)
            return;
        var books = await _bookService.GetBooksAsync(new BookQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        });
        var updated = await _dialogService.ShowCopyEditorAsync(copy, books.Items, _copyService);
        if (updated is null)
            return;
        await RefreshAfterMutationAsync();
        ShowFeedback($"Copy \"{updated.InventoryCode}\" updated successfully.", false);
    }

    public async Task ViewCopyDetailsAsync(BookCopy? copy)
    {
        if (copy is null)
            return;
        var fresh = await _copyService.GetCopyByIdAsync(copy.Id) ?? copy;
        var action = await _dialogService.ShowCopyDetailsAsync(fresh);
        if (action == CopyDetailsAction.EditRequested)
            await EditCopyAsync(fresh);
    }

    public async Task DeleteCopyAsync(BookCopy? copy)
    {
        if (copy is null)
            return;
        var confirmed = await _dialogService.ConfirmDeleteCopyAsync(copy);
        if (!confirmed)
            return;
        try
        {
            await _copyService.DeleteCopyAsync(copy.Id);
            await RefreshAfterMutationAsync();
            ShowFeedback($"Copy \"{copy.InventoryCode}\" deleted.", false);
        }
        catch (Exception ex)
        {
            ShowFeedback($"Could not delete the copy: {ex.Message}", true);
            _errorReporter.Report(ex);
        }
    }

    private Task EditSelectedOrParamAsync() => EditCopyAsync(SelectedCopy);
    private Task ViewSelectedOrParamAsync() => ViewCopyDetailsAsync(SelectedCopy);
    private Task DeleteSelectedOrParamAsync() => DeleteCopyAsync(SelectedCopy);

    private void ClearFilters()
    {
        _searchTimer.Stop();
        SearchText = string.Empty;
        SelectedStatus = null;
        SelectedLocation = "All Locations";
        _currentPage = 1;
        _ = LoadCopiesAsync();
    }

    private void GoToPreviousPage()
    {
        if (!CanGoPreviousPage)
            return;
        CurrentPage--;
        _ = LoadCopiesAsync();
    }

    private void GoToNextPage()
    {
        if (!CanGoNextPage)
            return;
        CurrentPage++;
        _ = LoadCopiesAsync();
    }

    private void ScheduleSearch()
    {
        _searchTimer.Stop();
        _loadCancellation?.Cancel();
        _searchTimer.Start();
    }

    private void OnCopiesChanged()
    {
        _ = LoadCopiesAsync();
    }

    private void OnSharedSearchChanged(string query, object? source)
    {
        if (!ReferenceEquals(source, this))
            OnSearchQueryChanged(query);
    }

    private async Task RefreshAfterMutationAsync()
    {
        var locations = await _copyService.GetLocationsAsync();
        Locations.Clear();
        Locations.Add("All Locations");
        foreach (var location in locations)
            Locations.Add(location);
        await LoadCopiesAsync();
    }

    private void ShowFeedback(string message, bool isError)
    {
        IsFeedbackError = isError;
        FeedbackMessage = message;
    }
}
