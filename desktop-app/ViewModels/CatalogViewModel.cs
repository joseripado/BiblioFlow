using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class CatalogViewModel : ViewModelBase
{
    private static readonly Category AllCategoriesOption = new()
    {
        Id = Guid.Empty,
        Name = "All Categories"
    };

    private readonly IBookService _bookService;
    private readonly IBookDialogService _dialogService;
    private readonly ISearchStateService _searchStateService;
    private readonly IUserFacingErrorReporter _errorReporter;
    private readonly DispatcherTimer _searchDebounceTimer;
    private CancellationTokenSource? _loadCancellation;

    private bool _isInitialized;
    private bool _isLoading;
    private bool _suppressReload;
    private string _searchText = string.Empty;
    private Category _selectedCategory = AllCategoriesOption;
    private Book? _selectedBook;
    private BookSortField _sortField = BookSortField.Title;
    private bool _sortDescending;
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _totalCount;
    private int _totalPages = 1;
    private string? _feedbackMessage;
    private bool _isFeedbackError;

    public CatalogViewModel(
        IBookService bookService,
        IBookDialogService dialogService,
        ISearchStateService searchStateService,
        IUserFacingErrorReporter errorReporter,
        ICopyService? copyService = null)
    {
        _bookService = bookService ?? throw new ArgumentNullException(nameof(bookService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _searchStateService = searchStateService ?? throw new ArgumentNullException(nameof(searchStateService));
        _errorReporter = errorReporter ?? throw new ArgumentNullException(nameof(errorReporter));
        if (copyService is not null)
            copyService.CopiesChanged += OnCopiesChanged;
        _searchDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(275)
        };
        _searchDebounceTimer.Tick += OnSearchDebounceTick;
        _searchStateService.Changed += OnSharedSearchChanged;

        Title = "Catalog";

        LoadCommand = new AsyncRelayCommand(InitializeAsync, errorReporter: _errorReporter);
        NewBookCommand = new AsyncRelayCommand(CreateBookAsync, errorReporter: _errorReporter);
        EditBookCommand = new AsyncRelayCommand(EditSelectedOrParamAsync, errorReporter: _errorReporter);
        ViewDetailsCommand = new AsyncRelayCommand(ViewSelectedOrParamAsync, errorReporter: _errorReporter);
        DeleteBookCommand = new AsyncRelayCommand(DeleteSelectedOrParamAsync, errorReporter: _errorReporter);

        EditRowCommand = new AsyncRelayCommand<Book>(EditBookAsync, errorReporter: _errorReporter);
        ViewRowDetailsCommand = new AsyncRelayCommand<Book>(ViewBookDetailsAsync, errorReporter: _errorReporter);
        DeleteRowCommand = new AsyncRelayCommand<Book>(DeleteBookAsync, errorReporter: _errorReporter);

        ClearFiltersCommand = new RelayCommand(ClearFilters);
        PreviousPageCommand = new RelayCommand(GoToPreviousPage, () => CanGoPreviousPage);
        NextPageCommand = new RelayCommand(GoToNextPage, () => CanGoNextPage);
        DismissFeedbackCommand = new RelayCommand(() => FeedbackMessage = null);
    }

    public ObservableCollection<Book> Books { get; } = [];
    public ObservableCollection<Category> Categories { get; } = [AllCategoriesOption];
    public IReadOnlyList<int> PageSizeOptions { get; } = [8, 10, 15, 25];

    public ICommand LoadCommand { get; }
    public ICommand NewBookCommand { get; }
    public ICommand EditBookCommand { get; }
    public ICommand ViewDetailsCommand { get; }
    public ICommand DeleteBookCommand { get; }
    public ICommand EditRowCommand { get; }
    public ICommand ViewRowDetailsCommand { get; }
    public ICommand DeleteRowCommand { get; }
    public ICommand ClearFiltersCommand { get; }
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
                OnPropertyChanged(nameof(HasActiveFilters));
                if (!_suppressReload)
                {
                    _currentPage = 1;
                    _searchStateService.SetQuery(normalized, this);
                    ScheduleSearch();
                }
            }
        }
    }

    public Category SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            var next = value ?? AllCategoriesOption;
            if (SetProperty(ref _selectedCategory, next))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                if (!_suppressReload)
                {
                    _currentPage = 1;
                    _searchDebounceTimer.Stop();
                    _ = LoadBooksAsync();
                }
            }
        }
    }

    public Book? SelectedBook
    {
        get => _selectedBook;
        set
        {
            if (SetProperty(ref _selectedBook, value))
            {
                OnPropertyChanged(nameof(HasSelectedBook));
            }
        }
    }

    public bool HasSelectedBook => SelectedBook is not null;

    public BookSortField SortField
    {
        get => _sortField;
        private set => SetProperty(ref _sortField, value);
    }

    public bool SortDescending
    {
        get => _sortDescending;
        private set => SetProperty(ref _sortDescending, value);
    }

    public int CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (SetProperty(ref _currentPage, value))
            {
                OnPropertyChanged(nameof(PaginationSummary));
                OnPropertyChanged(nameof(CanGoPreviousPage));
                OnPropertyChanged(nameof(CanGoNextPage));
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
                if (!_suppressReload)
                {
                    _currentPage = 1;
                    _searchDebounceTimer.Stop();
                    _ = LoadBooksAsync();
                }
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
                OnPropertyChanged(nameof(CatalogCountSummary));
                OnPropertyChanged(nameof(PaginationSummary));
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
                OnPropertyChanged(nameof(CanGoPreviousPage));
                OnPropertyChanged(nameof(CanGoNextPage));
                PreviousPageCommand.NotifyCanExecuteChanged();
                NextPageCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasBooks => Books.Count > 0;
    public bool CanGoPreviousPage => CurrentPage > 1;
    public bool CanGoNextPage => CurrentPage < TotalPages;
    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) || SelectedCategory.Id != Guid.Empty;

    public string CatalogCountSummary => TotalCount == 1
        ? "1 work found"
        : $"{TotalCount.ToString("N0", CultureInfo.GetCultureInfo("en-US"))} works found";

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
            var categories = await _bookService.GetCategoriesAsync();
            _suppressReload = true;
            try
            {
                Categories.Clear();
                Categories.Add(AllCategoriesOption);
                foreach (var cat in categories)
                {
                    Categories.Add(cat);
                }
                SelectedCategory = AllCategoriesOption;
            }
            finally
            {
                _suppressReload = false;
            }
            _isInitialized = true;
        }

        await LoadBooksAsync();
    }

    public async Task LoadBooksAsync(CancellationToken cancellationToken = default)
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cts = _loadCancellation;
        var token = cts.Token;

        try
        {
            IsLoading = true;
            var query = new BookQuery
            {
                SearchText = SearchText,
                CategoryId = SelectedCategory.Id == Guid.Empty ? null : SelectedCategory.Id,
                SortField = SortField,
                SortDescending = SortDescending,
                Page = _currentPage,
                PageSize = PageSize
            };

            var result = await _bookService.GetBooksAsync(query, token);
            if (token.IsCancellationRequested || !ReferenceEquals(_loadCancellation, cts))
                return;

            var previousId = SelectedBook?.Id;

            Books.Clear();
            foreach (var book in result.Items)
            {
                Books.Add(book);
            }

            TotalCount = result.TotalCount;
            TotalPages = result.TotalPages;
            CurrentPage = result.Page;

            SelectedBook = previousId.HasValue
                ? Books.FirstOrDefault(b => b.Id == previousId.Value)
                : Books.FirstOrDefault();

            OnPropertyChanged(nameof(HasBooks));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ShowFeedback($"Could not load the catalog: {ex.Message}", isError: true);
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
        if (string.Equals(_searchText, next, StringComparison.Ordinal)) return;
        SearchText = next;
    }

    public Task ApplySortingAsync(BookSortField field, bool descending)
    {
        _searchDebounceTimer.Stop();
        SortField = field;
        SortDescending = descending;
        _currentPage = 1;
        return LoadBooksAsync();
    }

    public async Task CreateBookAsync()
    {
        var editableCategories = Categories.Where(c => c.Id != Guid.Empty).ToList();
        var created = await _dialogService.ShowBookEditorAsync(null, editableCategories, _bookService);
        if (created is null) return;

        await LoadBooksAsync();
        SelectedBook = Books.FirstOrDefault(b => b.Id == created.Id) ?? SelectedBook;
        ShowFeedback($"Book \"{created.Title}\" created successfully.", isError: false);
    }

    public async Task EditBookAsync(Book? book)
    {
        if (book is null) return;
        var editableCategories = Categories.Where(c => c.Id != Guid.Empty).ToList();
        var updated = await _dialogService.ShowBookEditorAsync(book, editableCategories, _bookService);
        if (updated is null) return;

        await LoadBooksAsync();
        SelectedBook = Books.FirstOrDefault(b => b.Id == updated.Id) ?? SelectedBook;
        ShowFeedback($"Book \"{updated.Title}\" updated successfully.", isError: false);
    }

    public async Task ViewBookDetailsAsync(Book? book)
    {
        if (book is null) return;
        var fresh = await _bookService.GetBookByIdAsync(book.Id) ?? book;
        var action = await _dialogService.ShowBookDetailsAsync(fresh);
        if (action == BookDetailsAction.EditRequested)
        {
            await EditBookAsync(fresh);
        }
    }

    public async Task DeleteBookAsync(Book? book)
    {
        if (book is null) return;

        var confirmed = await _dialogService.ConfirmDeleteBookAsync(book);
        if (!confirmed) return;

        try
        {
            await _bookService.DeleteBookAsync(book.Id);
            await LoadBooksAsync();
            ShowFeedback($"Book \"{book.Title}\" removed from the catalog.", isError: false);
        }
        catch (Exception ex)
        {
            ShowFeedback($"Could not delete the book: {ex.Message}", isError: true);
        }
    }

    private Task EditSelectedOrParamAsync() => EditBookAsync(SelectedBook);
    private Task ViewSelectedOrParamAsync() => ViewBookDetailsAsync(SelectedBook);
    private Task DeleteSelectedOrParamAsync() => DeleteBookAsync(SelectedBook);

    private void ClearFilters()
    {
        _suppressReload = true;
        try
        {
            SearchText = string.Empty;
            SelectedCategory = AllCategoriesOption;
            _currentPage = 1;
        }
        finally
        {
            _suppressReload = false;
        }

        _searchDebounceTimer.Stop();
        _ = LoadBooksAsync();
    }

    private void GoToPreviousPage()
    {
        if (!CanGoPreviousPage) return;
        CurrentPage--;
        _ = LoadBooksAsync();
    }

    private void GoToNextPage()
    {
        if (!CanGoNextPage) return;
        CurrentPage++;
        _ = LoadBooksAsync();
    }

    private void OnCopiesChanged()
    {
        _ = LoadBooksAsync();
    }

    private void ShowFeedback(string message, bool isError)
    {
        IsFeedbackError = isError;
        FeedbackMessage = message;
    }

    private void ScheduleSearch()
    {
        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
        _loadCancellation?.Cancel();
    }

    private void OnSearchDebounceTick(object? sender, EventArgs e)
    {
        _searchDebounceTimer.Stop();
        _ = LoadBooksAsync();
    }

    private void OnSharedSearchChanged(string query, object? source)
    {
        if (ReferenceEquals(source, this))
            return;

        OnSearchQueryChanged(query);
    }
}
