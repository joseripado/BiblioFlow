using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;
using Microsoft.Extensions.Logging;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private readonly INavigationCatalogService _navigationService;
    private readonly INavigationViewModelFactory _viewModelFactory;
    private readonly ISearchStateService _searchStateService;
    private readonly IApplicationPreferencesService _preferencesService;
    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly DashboardViewModel _dashboardViewModel;
    private readonly CatalogViewModel _catalogViewModel;
    private readonly CopiesViewModel _copiesViewModel;
    private readonly MembersViewModel _membersViewModel;
    private readonly LoansViewModel _loansViewModel;
    private readonly ReservationsViewModel _reservationsViewModel;
    private readonly Dictionary<NavigationSection, ViewModelBase> _sectionCache = [];
    private readonly IOverdueLoanCountService? _overdueLoanCountService;
    private readonly NavigationItem? _loansNavigationItem;
    private int _overdueBadgeVersion;
    private long? _overdueBadgeUpdatedAt;
    private bool _isInitializing;

    /// <summary>Navigating back to Dashboard or Loans re-reads the count only if it is older than this.</summary>
    internal static readonly TimeSpan OverdueBadgeFreshness = TimeSpan.FromSeconds(30);

    private NavigationItem _selectedNavigationItem;
    private ViewModelBase _currentViewModel;
    private string _searchQuery = string.Empty;
    private bool _hasExplicitNavigation;
    private bool _isApplyingStartupPreference;

    public MainWindowViewModel(
        IUserSessionService userSessionService,
        INavigationCatalogService navigationService,
        DashboardViewModel dashboardViewModel,
        CatalogViewModel catalogViewModel,
        CopiesViewModel copiesViewModel,
        MembersViewModel membersViewModel,
        LoansViewModel loansViewModel,
        ReservationsViewModel reservationsViewModel,
        INavigationViewModelFactory viewModelFactory,
        ISearchStateService searchStateService,
        IApplicationPreferencesService preferencesService,
        ILogger<MainWindowViewModel> logger,
        IOverdueLoanCountService? overdueLoanCountService = null)
    {
        ArgumentNullException.ThrowIfNull(userSessionService);
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        _viewModelFactory = viewModelFactory ?? throw new ArgumentNullException(nameof(viewModelFactory));
        _searchStateService = searchStateService ?? throw new ArgumentNullException(nameof(searchStateService));
        _preferencesService = preferencesService ?? throw new ArgumentNullException(nameof(preferencesService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        CurrentOperator = userSessionService.GetCurrentOperator();
        EnvironmentStatus = EnvironmentStatus.FromSession(userSessionService);

        // Copies: the catalog's items are shared, and this window updates badges on its own items.
        foreach (var item in _navigationService.GetNavigationItems())
        {
            NavigationItems.Add(item.Clone());
        }

        // With a live overdue count (Supabase mode) the Loans badge shows only real data; mock mode keeps its catalog badge.
        _overdueLoanCountService = overdueLoanCountService;
        if (_overdueLoanCountService is not null)
        {
            _loansNavigationItem = NavigationItems.FirstOrDefault(item => item.Section == NavigationSection.Loans);
            if (_loansNavigationItem is not null)
                _loansNavigationItem.BadgeText = null;
        }

        _dashboardViewModel = dashboardViewModel ?? throw new ArgumentNullException(nameof(dashboardViewModel));
        _catalogViewModel = catalogViewModel ?? throw new ArgumentNullException(nameof(catalogViewModel));
        _copiesViewModel = copiesViewModel ?? throw new ArgumentNullException(nameof(copiesViewModel));
        _membersViewModel = membersViewModel ?? throw new ArgumentNullException(nameof(membersViewModel));
        _loansViewModel = loansViewModel ?? throw new ArgumentNullException(nameof(loansViewModel));
        _reservationsViewModel = reservationsViewModel ?? throw new ArgumentNullException(nameof(reservationsViewModel));
        _dashboardViewModel.ConfigureNavigation(NavigateTo);
        if (_overdueLoanCountService is not null)
        {
            _dashboardViewModel.SummaryLoaded += summary => ApplyOverdueLoanCount(summary.OverdueLoans);
            _loansViewModel.LoansChanged += () => _ = RefreshOverdueLoanBadgeAsync();
        }
        _sectionCache[NavigationSection.Dashboard] = _dashboardViewModel;
        _sectionCache[NavigationSection.Catalog] = _catalogViewModel;
        _sectionCache[NavigationSection.Copies] = _copiesViewModel;
        _sectionCache[NavigationSection.Members] = _membersViewModel;
        _sectionCache[NavigationSection.Loans] = _loansViewModel;
        _sectionCache[NavigationSection.Reservations] = _reservationsViewModel;

        _selectedNavigationItem = NavigationItems.First(i => i.Section == NavigationSection.Dashboard);
        _currentViewModel = _dashboardViewModel;

        NavigateCommand = new RelayCommand<NavigationSection>(NavigateTo);
        SignOutCommand = new RelayCommand(() => SignOutRequested?.Invoke(this, EventArgs.Empty));
        ClearSearchCommand = new RelayCommand(() => SearchQuery = string.Empty, () => !string.IsNullOrEmpty(SearchQuery));
        _searchStateService.Changed += OnSharedSearchChanged;
    }

    public ObservableCollection<NavigationItem> NavigationItems { get; } = [];

    public UserSession CurrentOperator { get; }
    public EnvironmentStatus EnvironmentStatus { get; }

    public ICommand NavigateCommand { get; }
    public ICommand SignOutCommand { get; }
    public RelayCommand ClearSearchCommand { get; }

    public event EventHandler? SignOutRequested;

    public NavigationItem SelectedNavigationItem
    {
        get => _selectedNavigationItem;
        set
        {
            if (value is null) return;
            if (SetProperty(ref _selectedNavigationItem, value))
            {
                if (!_isApplyingStartupPreference)
                    _hasExplicitNavigation = true;
                SwitchToSection(value.Section);
            }
        }
    }

    public ViewModelBase CurrentViewModel
    {
        get => _currentViewModel;
        private set => SetProperty(ref _currentViewModel, value);
    }

    public string CurrentSectionTitle => SelectedNavigationItem.Title;
    public string CurrentSectionSubtitle => SelectedNavigationItem.Subtitle;

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                ClearSearchCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(HasSearchQuery));
                _searchStateService.SetQuery(value, this);
                CurrentViewModel.OnSearchQueryChanged(_searchQuery);
            }
        }
    }

    public bool HasSearchQuery => !string.IsNullOrEmpty(SearchQuery);

    public string TodayFormatted => DateTime.Today.ToString("dddd, MMMM dd, yyyy",
        System.Globalization.CultureInfo.GetCultureInfo("en-US"));

    public async Task InitializeAsync()
    {
        _isInitializing = true;
        try
        {
            await InitializeSectionsAsync();
        }
        finally
        {
            _isInitializing = false;
            // The dashboard load normally supplies the count; read it only if that did not happen.
            if (_overdueBadgeUpdatedAt is null)
                await RefreshOverdueLoanBadgeAsync();
        }
    }

    /// <summary>
    /// Reads the overdue loan count and updates the Loans badge. Failures keep the last known value
    /// (hidden if none was ever loaded) and are logged instead of surfacing to the user.
    /// </summary>
    public async Task RefreshOverdueLoanBadgeAsync()
    {
        if (_overdueLoanCountService is null)
            return;

        var version = ++_overdueBadgeVersion;
        try
        {
            var count = await _overdueLoanCountService.GetOverdueLoanCountAsync();
            if (version == _overdueBadgeVersion)
                ApplyOverdueLoanCount(count);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Could not refresh the overdue loan badge.");
        }
    }

    private void ApplyOverdueLoanCount(int count)
    {
        // Any in-flight request is older than this value, so its result must not overwrite it.
        _overdueBadgeVersion++;
        _overdueBadgeUpdatedAt = Environment.TickCount64;
        if (_loansNavigationItem is not null)
        {
            _loansNavigationItem.BadgeText = count > 0
                ? count.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("en-US"))
                : null;
        }
    }

    private void RefreshOverdueLoanBadgeIfStale()
    {
        if (_overdueLoanCountService is null || _isInitializing)
            return;
        if (_overdueBadgeUpdatedAt is { } updatedAt &&
            Environment.TickCount64 - updatedAt < OverdueBadgeFreshness.TotalMilliseconds)
        {
            return;
        }

        _ = RefreshOverdueLoanBadgeAsync();
    }

    private async Task InitializeSectionsAsync()
    {
        try
        {
            var preferences = await _preferencesService.LoadAsync();
            if (!_hasExplicitNavigation)
                ApplyStartupSection(preferences.StartupSection);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogError(exception, "Could not load local application preferences.");
            if (!_hasExplicitNavigation)
                NavigateTo(NavigationSection.Settings);
        }

        await Task.WhenAll(
            _dashboardViewModel.LoadAsync(),
            _catalogViewModel.InitializeAsync(),
            _copiesViewModel.InitializeAsync(),
            _membersViewModel.InitializeAsync(),
            _loansViewModel.InitializeAsync(),
            _reservationsViewModel.InitializeAsync());
    }

    public void NavigateTo(NavigationSection section)
    {
        if (!_isApplyingStartupPreference)
            _hasExplicitNavigation = true;

        var item = NavigationItems.FirstOrDefault(i => i.Section == section);
        if (item is null) return;

        if (!ReferenceEquals(SelectedNavigationItem, item))
        {
            SelectedNavigationItem = item;
        }
        else
        {
            SwitchToSection(section);
        }
    }

    private void ApplyStartupSection(NavigationSection section)
    {
        if (!Enum.IsDefined(section))
            throw new InvalidDataException("The configured startup section is not supported.");
        if (!NavigationItems.Any(item => item.Section == section))
        {
            _logger.LogWarning("Configured startup section {Section} is not available.", section);
            return;
        }

        _isApplyingStartupPreference = true;
        try
        {
            NavigateTo(section);
        }
        finally
        {
            _isApplyingStartupPreference = false;
        }
    }

    private void SwitchToSection(NavigationSection section)
    {
        var isNewViewModel = false;
        if (!_sectionCache.TryGetValue(section, out var vm))
        {
            vm = _viewModelFactory.CreatePlaceholder(section, NavigateTo);
            _sectionCache[section] = vm;
            isNewViewModel = true;
        }

        CurrentViewModel = vm;
        CurrentViewModel.OnSearchQueryChanged(_searchQuery);
        if (section is NavigationSection.Dashboard or NavigationSection.Loans)
            RefreshOverdueLoanBadgeIfStale();
        if (isNewViewModel && vm is ReportsViewModel reportsViewModel)
            _ = reportsViewModel.InitializeAsync();
        if (isNewViewModel && vm is SettingsViewModel settingsViewModel)
            _ = settingsViewModel.InitializeAsync();
        OnPropertyChanged(nameof(CurrentSectionTitle));
        OnPropertyChanged(nameof(CurrentSectionSubtitle));
    }

    private void OnSharedSearchChanged(string query, object? source)
    {
        if (ReferenceEquals(source, this))
            return;

        SearchQuery = query;
    }
}
