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
        ILogger<MainWindowViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(userSessionService);
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        _viewModelFactory = viewModelFactory ?? throw new ArgumentNullException(nameof(viewModelFactory));
        _searchStateService = searchStateService ?? throw new ArgumentNullException(nameof(searchStateService));
        _preferencesService = preferencesService ?? throw new ArgumentNullException(nameof(preferencesService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        CurrentOperator = userSessionService.GetCurrentOperator();

        foreach (var item in _navigationService.GetNavigationItems())
        {
            NavigationItems.Add(item);
        }

        _dashboardViewModel = dashboardViewModel ?? throw new ArgumentNullException(nameof(dashboardViewModel));
        _catalogViewModel = catalogViewModel ?? throw new ArgumentNullException(nameof(catalogViewModel));
        _copiesViewModel = copiesViewModel ?? throw new ArgumentNullException(nameof(copiesViewModel));
        _membersViewModel = membersViewModel ?? throw new ArgumentNullException(nameof(membersViewModel));
        _loansViewModel = loansViewModel ?? throw new ArgumentNullException(nameof(loansViewModel));
        _reservationsViewModel = reservationsViewModel ?? throw new ArgumentNullException(nameof(reservationsViewModel));
        _dashboardViewModel.ConfigureNavigation(NavigateTo);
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
