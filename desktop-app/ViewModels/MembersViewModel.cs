using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class MembersViewModel : ViewModelBase
{
    private readonly IMemberService _memberService;
    private readonly IMemberDialogService _dialogService;
    private readonly ISearchStateService _searchStateService;
    private readonly IUserFacingErrorReporter _errorReporter;
    private readonly DispatcherTimer _searchTimer;
    private CancellationTokenSource? _loadCancellation;
    private string _searchText = string.Empty;
    private ProfileRole? _selectedRole;
    private ProfileStatus? _selectedStatus;
    private MemberProfile? _selectedMember;
    private MemberSortField _sortField = MemberSortField.FullName;
    private bool _sortDescending;
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _totalCount;
    private int _totalPages = 1;
    private bool _isLoading;
    private string? _feedbackMessage;
    private bool _isFeedbackError;
    private bool _isInitialized;

    public MembersViewModel(
        IMemberService memberService,
        IMemberDialogService dialogService,
        ISearchStateService searchStateService,
        IUserFacingErrorReporter errorReporter)
    {
        _memberService = memberService ?? throw new ArgumentNullException(nameof(memberService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _searchStateService = searchStateService ?? throw new ArgumentNullException(nameof(searchStateService));
        _errorReporter = errorReporter ?? throw new ArgumentNullException(nameof(errorReporter));
        Title = "Members";

        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(275) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            _ = LoadMembersAsync();
        };
        _searchStateService.Changed += OnSharedSearchChanged;

        LoadCommand = new AsyncRelayCommand(InitializeAsync, errorReporter: _errorReporter);
        ViewDetailsCommand = new AsyncRelayCommand<MemberProfile>(ViewMemberDetailsAsync, errorReporter: _errorReporter);
        AddMemberCommand = new AsyncRelayCommand(AddMemberAsync, errorReporter: _errorReporter);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        PreviousPageCommand = new RelayCommand(GoToPreviousPage, () => CanGoPreviousPage);
        NextPageCommand = new RelayCommand(GoToNextPage, () => CanGoNextPage);
        DismissFeedbackCommand = new RelayCommand(() => FeedbackMessage = null);
    }

    public ObservableCollection<MemberProfile> Members { get; } = [];
    public IReadOnlyList<int> PageSizeOptions { get; } = [8, 10, 15, 25];
    public IReadOnlyList<MemberFilterOption<ProfileRole?>> RoleOptions { get; } =
    [
        new("All Roles", null),
        new("Member", ProfileRole.Member),
        new("Librarian", ProfileRole.Librarian),
        new("Admin", ProfileRole.Admin)
    ];
    public IReadOnlyList<MemberFilterOption<ProfileStatus?>> StatusOptions { get; } =
    [
        new("All Statuses", null),
        new("Active", ProfileStatus.Active),
        new("Sanctioned", ProfileStatus.Sanctioned),
        new("Deregistered", ProfileStatus.Deregistered)
    ];

    public ICommand LoadCommand { get; }
    public ICommand ViewDetailsCommand { get; }
    public ICommand AddMemberCommand { get; }
    public bool CanAddMembers => _memberService.CanCreateMembers;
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

    public ProfileRole? SelectedRole
    {
        get => _selectedRole;
        set
        {
            if (SetProperty(ref _selectedRole, value))
            {
                _currentPage = 1;
                OnPropertyChanged(nameof(HasActiveFilters));
                _searchTimer.Stop();
                _ = LoadMembersAsync();
            }
        }
    }

    public ProfileStatus? SelectedStatus
    {
        get => _selectedStatus;
        set
        {
            if (SetProperty(ref _selectedStatus, value))
            {
                _currentPage = 1;
                OnPropertyChanged(nameof(HasActiveFilters));
                _searchTimer.Stop();
                _ = LoadMembersAsync();
            }
        }
    }

    public MemberProfile? SelectedMember
    {
        get => _selectedMember;
        set => SetProperty(ref _selectedMember, value);
    }

    public bool HasMembers => Members.Count > 0;
    public bool ShowEmptyState => !IsLoading && !HasMembers;
    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) || SelectedRole.HasValue || SelectedStatus.HasValue;
    public bool CanGoPreviousPage => CurrentPage > 1;
    public bool CanGoNextPage => CurrentPage < TotalPages;
    public string MemberCountSummary => TotalCount == 1
        ? "1 member found"
        : $"{TotalCount.ToString("N0", CultureInfo.GetCultureInfo("en-US"))} members found";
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
                _ = LoadMembersAsync();
            }
        }
    }

    public int TotalCount
    {
        get => _totalCount;
        private set
        {
            if (SetProperty(ref _totalCount, value))
                OnPropertyChanged(nameof(MemberCountSummary));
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
        if (!_isInitialized)
            _isInitialized = true;
        OnPropertyChanged(nameof(CanAddMembers));
        await LoadMembersAsync();
    }

    public override void OnSearchQueryChanged(string query)
    {
        var next = query ?? string.Empty;
        if (!string.Equals(_searchText, next, StringComparison.Ordinal))
            SearchText = next;
    }

    public async Task LoadMembersAsync(CancellationToken cancellationToken = default)
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cts = _loadCancellation;

        try
        {
            IsLoading = true;
            var result = await _memberService.GetMembersAsync(new MemberQuery
            {
                SearchText = SearchText,
                Role = SelectedRole,
                Status = SelectedStatus,
                SortField = _sortField,
                SortDescending = _sortDescending,
                Page = CurrentPage,
                PageSize = PageSize
            }, cts.Token);

            if (cts.IsCancellationRequested || !ReferenceEquals(_loadCancellation, cts))
                return;

            Members.Clear();
            foreach (var member in result.Items)
                Members.Add(member);
            OnPropertyChanged(nameof(HasMembers));
            OnPropertyChanged(nameof(ShowEmptyState));
            TotalCount = result.TotalCount;
            TotalPages = result.TotalPages;
            CurrentPage = result.Page;
            SelectedMember = Members.FirstOrDefault(member => member.Id == SelectedMember?.Id) ??
                             Members.FirstOrDefault();
            FeedbackMessage = null;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not load members. Please try again.", true);
            _errorReporter.Report(ex);
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cts))
                IsLoading = false;
        }
    }

    public async Task ViewMemberDetailsAsync(MemberProfile? member)
    {
        if (member is null)
            return;

        try
        {
            var changed = await _dialogService.ShowMemberDetailsAsync(member);
            if (changed)
            {
                await LoadMembersAsync();
                ShowFeedback($"Role updated for {member.FullName}.", false);
            }
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not open member details. Please try again.", true);
            _errorReporter.Report(ex);
        }
    }

    public async Task AddMemberAsync()
    {
        try
        {
            var created = await _dialogService.ShowNewMemberAsync(_memberService);
            if (created is null)
                return;

            await LoadMembersAsync();
            SelectedMember = Members.FirstOrDefault(member => member.Id == created.Id) ?? SelectedMember;
            ShowFeedback($"{created.FullName} was added as a member.", false);
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not add the member. Please try again.", true);
            _errorReporter.Report(ex);
        }
    }

    public Task ApplySortingAsync(MemberSortField field, bool descending)
    {
        if (!Enum.IsDefined(field))
            throw new ArgumentOutOfRangeException(nameof(field));
        _searchTimer.Stop();
        _sortField = field;
        _sortDescending = descending;
        _currentPage = 1;
        return LoadMembersAsync();
    }

    private void ClearFilters()
    {
        _searchTimer.Stop();
        SearchText = string.Empty;
        SelectedRole = null;
        SelectedStatus = null;
        _currentPage = 1;
        _ = LoadMembersAsync();
    }

    private void GoToPreviousPage()
    {
        if (!CanGoPreviousPage)
            return;
        CurrentPage--;
        _ = LoadMembersAsync();
    }

    private void GoToNextPage()
    {
        if (!CanGoNextPage)
            return;
        CurrentPage++;
        _ = LoadMembersAsync();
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
