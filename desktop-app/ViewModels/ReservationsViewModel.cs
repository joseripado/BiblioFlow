using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class ReservationsViewModel : ViewModelBase
{
    private readonly IReservationService _reservationService;
    private readonly IReservationDialogService _dialogService;
    private readonly ISearchStateService _searchStateService;
    private readonly IUserFacingErrorReporter _errorReporter;
    private readonly DispatcherTimer _searchTimer;
    private CancellationTokenSource? _loadCancellation;
    private string _searchText = string.Empty;
    private ReservationStatus? _selectedStatus;
    private DateTime? _requestedFrom;
    private DateTime? _requestedThrough;
    private ReservationListItem? _selectedReservation;
    private ReservationSortField _sortField = ReservationSortField.RequestedAt;
    private bool _sortDescending = true;
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _totalCount;
    private int _totalPages = 1;
    private bool _isLoading;
    private string? _feedbackMessage;
    private bool _isFeedbackError;
    private bool _suspendFilterReload;

    public ReservationsViewModel(
        IReservationService reservationService,
        IReservationDialogService dialogService,
        ISearchStateService searchStateService,
        IUserFacingErrorReporter errorReporter)
    {
        _reservationService = reservationService ?? throw new ArgumentNullException(nameof(reservationService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _searchStateService = searchStateService ?? throw new ArgumentNullException(nameof(searchStateService));
        _errorReporter = errorReporter ?? throw new ArgumentNullException(nameof(errorReporter));
        Title = "Reservations";

        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(275) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            _ = LoadReservationsAsync();
        };
        _searchStateService.Changed += OnSharedSearchChanged;

        LoadCommand = new AsyncRelayCommand(InitializeAsync, errorReporter: _errorReporter);
        NewReservationCommand = new AsyncRelayCommand(
            CreateReservationAsync,
            () => CanCreateReservations,
            _errorReporter);
        ViewDetailsCommand = new AsyncRelayCommand<ReservationListItem>(
            ViewReservationDetailsAsync,
            errorReporter: _errorReporter);
        CancelReservationCommand = new AsyncRelayCommand<ReservationListItem>(
            CancelReservationAsync,
            reservation => reservation is not null &&
                           reservation.Status is ReservationStatus.Pending or ReservationStatus.ReadyForPickup,
            _errorReporter);
        PickupReservationCommand = new AsyncRelayCommand<ReservationListItem>(
            PickupReservationAsync,
            CanPickup,
            _errorReporter);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        PreviousPageCommand = new RelayCommand(GoToPreviousPage, () => CanGoPreviousPage);
        NextPageCommand = new RelayCommand(GoToNextPage, () => CanGoNextPage);
        DismissFeedbackCommand = new RelayCommand(() => FeedbackMessage = null);
    }

    public ObservableCollection<ReservationListItem> Reservations { get; } = [];
    public IReadOnlyList<int> PageSizeOptions { get; } = [8, 10, 15, 25];
    public IReadOnlyList<ReservationFilterOption<ReservationStatus?>> StatusOptions { get; } =
    [
        new("All Statuses", null),
        new("Pending", ReservationStatus.Pending),
        new("Ready for Pickup", ReservationStatus.ReadyForPickup),
        new("Completed", ReservationStatus.Completed),
        new("Expired", ReservationStatus.Expired),
        new("Cancelled", ReservationStatus.Cancelled)
    ];

    public ICommand LoadCommand { get; }
    public ICommand NewReservationCommand { get; }
    public ICommand ViewDetailsCommand { get; }
    public ICommand CancelReservationCommand { get; }
    public ICommand PickupReservationCommand { get; }
    public bool CanCreateReservations => _reservationService.CanCreateReservations;
    public bool CanProcessPickups => _reservationService.CanProcessPickups;
    public string? ReservationCreationNotice => CanCreateReservations
        ? null
        : "New reservations are created by members from their own account. Staff cannot reserve on behalf of a member.";
    public bool HasReservationCreationNotice => !CanCreateReservations;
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

    public ReservationStatus? SelectedStatus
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

    public DateTime? RequestedFrom
    {
        get => _requestedFrom;
        set
        {
            if (!SetProperty(ref _requestedFrom, value))
                return;
            _currentPage = 1;
            OnPropertyChanged(nameof(HasActiveFilters));
            ReloadIfValidFilters();
        }
    }

    public DateTime? RequestedThrough
    {
        get => _requestedThrough;
        set
        {
            if (!SetProperty(ref _requestedThrough, value))
                return;
            _currentPage = 1;
            OnPropertyChanged(nameof(HasActiveFilters));
            ReloadIfValidFilters();
        }
    }

    public ReservationListItem? SelectedReservation
    {
        get => _selectedReservation;
        set => SetProperty(ref _selectedReservation, value);
    }

    public bool HasReservations => Reservations.Count > 0;
    public bool ShowEmptyState => !IsLoading && !HasReservations;
    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) ||
        SelectedStatus.HasValue ||
        RequestedFrom.HasValue ||
        RequestedThrough.HasValue;
    public bool CanGoPreviousPage => CurrentPage > 1;
    public bool CanGoNextPage => CurrentPage < TotalPages;
    public string ReservationCountSummary => TotalCount == 1
        ? "1 reservation found"
        : $"{TotalCount.ToString("N0", CultureInfo.GetCultureInfo("en-US"))} reservations found";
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
            _ = LoadReservationsAsync();
        }
    }

    public int TotalCount
    {
        get => _totalCount;
        private set
        {
            if (SetProperty(ref _totalCount, value))
                OnPropertyChanged(nameof(ReservationCountSummary));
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

    public async Task InitializeAsync()
    {
        await LoadReservationsAsync();
    }

    public override void OnSearchQueryChanged(string query)
    {
        var next = query ?? string.Empty;
        if (!string.Equals(_searchText, next, StringComparison.Ordinal))
            SearchText = next;
    }

    public async Task LoadReservationsAsync(CancellationToken cancellationToken = default)
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cts = _loadCancellation;

        try
        {
            if (!AreDateFiltersValid())
            {
                ShowFeedback("The end date must be on or after the start date.", true);
                return;
            }

            IsLoading = true;
            var result = await _reservationService.GetReservationsAsync(new ReservationQuery
            {
                SearchText = SearchText,
                Status = SelectedStatus,
                RequestedFrom = RequestedFrom,
                RequestedThrough = RequestedThrough,
                SortField = _sortField,
                SortDescending = _sortDescending,
                Page = CurrentPage,
                PageSize = PageSize
            }, cts.Token);

            if (cts.IsCancellationRequested || !ReferenceEquals(_loadCancellation, cts))
                return;

            Reservations.Clear();
            foreach (var reservation in result.Items)
                Reservations.Add(reservation);
            OnPropertyChanged(nameof(HasReservations));
            OnPropertyChanged(nameof(ShowEmptyState));
            TotalCount = result.TotalCount;
            TotalPages = result.TotalPages;
            CurrentPage = result.Page;
            SelectedReservation = Reservations.FirstOrDefault(
                reservation => reservation.Id == SelectedReservation?.Id) ?? Reservations.FirstOrDefault();
            FeedbackMessage = null;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not load reservations. Please try again.", true);
            _errorReporter.Report(ex);
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cts))
                IsLoading = false;
        }
    }

    public Task ApplySortingAsync(ReservationSortField field, bool descending)
    {
        if (!Enum.IsDefined(field))
            throw new ArgumentOutOfRangeException(nameof(field));
        _searchTimer.Stop();
        _sortField = field;
        _sortDescending = descending;
        _currentPage = 1;
        return LoadReservationsAsync();
    }

    public async Task CreateReservationAsync()
    {
        if (!CanCreateReservations)
        {
            ShowFeedback(ReservationCreationNotice!, true);
            return;
        }

        try
        {
            var created = await _dialogService.ShowCreateReservationAsync();
            if (created is null)
                return;
            _currentPage = 1;
            await LoadReservationsAsync();
            ShowFeedback(
                created.Status == ReservationStatus.ReadyForPickup
                    ? "Reservation created and ready for pickup."
                    : "Reservation added to the pending queue.",
                false);
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not create the reservation. Please try again.", true);
            _errorReporter.Report(ex);
        }
    }

    public async Task ViewReservationDetailsAsync(ReservationListItem? reservation)
    {
        if (reservation is null)
            return;

        try
        {
            var latest = await _reservationService.GetReservationByIdAsync(reservation.Id) ?? reservation;
            await _dialogService.ShowReservationDetailsAsync(latest);
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not open reservation details. Please try again.", true);
            _errorReporter.Report(ex);
        }
    }

    public async Task CancelReservationAsync(ReservationListItem? reservation)
    {
        if (reservation is null)
            return;
        if (reservation.Status is not (ReservationStatus.Pending or ReservationStatus.ReadyForPickup))
        {
            ShowFeedback("Only pending or ready-for-pickup reservations can be cancelled.", true);
            return;
        }

        try
        {
            if (!await _dialogService.ConfirmCancelReservationAsync(reservation))
                return;
            await _reservationService.CancelReservationAsync(reservation.Id);
            await LoadReservationsAsync();
            ShowFeedback("Reservation cancelled successfully.", false);
        }
        catch (Exception ex) when (
            ex is ArgumentException or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException)
        {
            ShowFeedback(ex.Message, true);
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not cancel the reservation. Please try again.", true);
            _errorReporter.Report(ex);
        }
    }

    public async Task PickupReservationAsync(ReservationListItem? reservation)
    {
        if (reservation is null)
            return;
        if (!CanPickup(reservation))
        {
            ShowFeedback(
                $"Only reservations that are ready for pickup within the {LoanPolicy.ReservationPickupHours}-hour deadline can be picked up.",
                true);
            return;
        }

        try
        {
            await _reservationService.PickupReservationAsync(reservation.Id);
            await LoadReservationsAsync();
            ShowFeedback(
                $"Reservation picked up. Copy {reservation.InventoryCode} is now on loan for {LoanPolicy.LoanPeriodDays} days.",
                false);
        }
        catch (Exception ex) when (
            ex is ArgumentException or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException)
        {
            ShowFeedback(ex.Message, true);
            await LoadReservationsAsync();
        }
        catch (Exception ex)
        {
            ShowFeedback("Could not process the pickup. Please try again.", true);
            _errorReporter.Report(ex);
        }
    }

    private bool CanPickup(ReservationListItem? reservation) =>
        reservation is not null &&
        CanProcessPickups &&
        reservation.Status == ReservationStatus.ReadyForPickup &&
        reservation.PickupDeadline > DateTimeOffset.Now;

    private void ClearFilters()
    {
        _searchTimer.Stop();
        _suspendFilterReload = true;
        SearchText = string.Empty;
        SelectedStatus = null;
        RequestedFrom = null;
        RequestedThrough = null;
        _suspendFilterReload = false;
        _currentPage = 1;
        _ = LoadReservationsAsync();
    }

    private void GoToPreviousPage()
    {
        if (!CanGoPreviousPage)
            return;
        CurrentPage--;
        _ = LoadReservationsAsync();
    }

    private void GoToNextPage()
    {
        if (!CanGoNextPage)
            return;
        CurrentPage++;
        _ = LoadReservationsAsync();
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
        !RequestedFrom.HasValue ||
        !RequestedThrough.HasValue ||
        RequestedFrom.Value.Date <= RequestedThrough.Value.Date;

    private void ReloadIfValidFilters()
    {
        if (_suspendFilterReload)
            return;
        _searchTimer.Stop();
        if (!AreDateFiltersValid())
        {
            ShowFeedback("The end date must be on or after the start date.", true);
            return;
        }
        _ = LoadReservationsAsync();
    }

    private void ShowFeedback(string message, bool isError)
    {
        IsFeedbackError = isError;
        FeedbackMessage = message;
    }
}
