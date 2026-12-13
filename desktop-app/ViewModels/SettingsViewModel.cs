using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class SettingsViewModel : ViewModelBase
{
    private readonly IApplicationPreferencesService _preferencesService;
    private readonly IUserSessionService _userSessionService;
    private readonly INavigationCatalogService _navigationCatalogService;
    private readonly IUserFacingErrorReporter _errorReporter;
    private readonly IMemberService _memberService;
    private MemberProfile? _profile;
    private bool _isProfileLoading;
    private string? _profileErrorMessage;
    private ApplicationPreferences _savedPreferences = ApplicationPreferences.Default;
    private NavigationSection _selectedStartupSection = NavigationSection.Dashboard;
    private bool _hasLoadError;
    private bool _isInitialized;
    private bool _isLoading;
    private bool _isSaving;
    private string? _feedbackMessage;
    private bool _isFeedbackError;

    public SettingsViewModel(
        IApplicationPreferencesService preferencesService,
        IUserSessionService userSessionService,
        INavigationCatalogService navigationCatalogService,
        IUserFacingErrorReporter errorReporter,
        IMemberService memberService)
    {
        _preferencesService = preferencesService ?? throw new ArgumentNullException(nameof(preferencesService));
        _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        _navigationCatalogService = navigationCatalogService ??
                                   throw new ArgumentNullException(nameof(navigationCatalogService));
        _errorReporter = errorReporter ?? throw new ArgumentNullException(nameof(errorReporter));
        _memberService = memberService ?? throw new ArgumentNullException(nameof(memberService));
        Title = "Settings";
        CurrentOperator = _userSessionService.GetCurrentOperator();
        StartupSectionOptions = _navigationCatalogService.GetNavigationItems();

        SavePreferencesCommand = new AsyncRelayCommand(
            SavePreferencesAsync,
            () => CanSavePreferences,
            _errorReporter);
        DismissFeedbackCommand = new RelayCommand(() => FeedbackMessage = null);
    }

    public UserSession CurrentOperator { get; }

    public MemberProfile? Profile
    {
        get => _profile;
        private set
        {
            if (!SetProperty(ref _profile, value))
                return;
            OnPropertyChanged(nameof(ProfileFullName));
            OnPropertyChanged(nameof(ProfileEmail));
            OnPropertyChanged(nameof(ProfileRole));
            OnPropertyChanged(nameof(ProfileStatus));
            OnPropertyChanged(nameof(ProfileMemberSince));
        }
    }

    public string ProfileFullName => Profile?.FullName ?? CurrentOperator.FullName;
    public string ProfileEmail => Profile is null ? CurrentOperator.Email : Profile.EmailDisplay;
    public string ProfileRole => Profile?.RoleLabel ?? CurrentOperator.RoleLabel;
    public string ProfileStatus => Profile?.StatusLabel ?? "Unavailable";
    public string ProfileMemberSince => Profile is null || Profile.CreatedAt == default
        ? "Unavailable"
        : Profile.CreatedAt.ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));

    public bool IsProfileLoading
    {
        get => _isProfileLoading;
        private set => SetProperty(ref _isProfileLoading, value);
    }

    public string? ProfileErrorMessage
    {
        get => _profileErrorMessage;
        private set
        {
            if (SetProperty(ref _profileErrorMessage, value))
                OnPropertyChanged(nameof(HasProfileError));
        }
    }

    public bool HasProfileError => !string.IsNullOrWhiteSpace(ProfileErrorMessage);
    public IReadOnlyList<NavigationItem> StartupSectionOptions { get; }
    public string ApplicationName => "BiblioFlow Desktop";
    public string ApplicationVersion
    {
        get
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            return version is null
                ? "Unavailable"
                : $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
        }
    }

    public ICommand SavePreferencesCommand { get; }
    public ICommand DismissFeedbackCommand { get; }

    public NavigationSection SelectedStartupSection
    {
        get => _selectedStartupSection;
        set
        {
            if (!Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (!SetProperty(ref _selectedStartupSection, value))
                return;
            OnPropertyChanged(nameof(CanSavePreferences));
            ((AsyncRelayCommand)SavePreferencesCommand).NotifyCanExecuteChanged();
        }
    }

    public bool CanSavePreferences =>
        !IsLoading &&
        !IsSaving &&
        (_hasLoadError || SelectedStartupSection != _savedPreferences.StartupSection);

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (!SetProperty(ref _isLoading, value))
                return;
            OnPropertyChanged(nameof(CanSavePreferences));
            ((AsyncRelayCommand)SavePreferencesCommand).NotifyCanExecuteChanged();
        }
    }

    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (!SetProperty(ref _isSaving, value))
                return;
            OnPropertyChanged(nameof(CanSavePreferences));
            ((AsyncRelayCommand)SavePreferencesCommand).NotifyCanExecuteChanged();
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
        var profileTask = LoadProfileAsync();
        IsLoading = true;
        try
        {
            _savedPreferences = await _preferencesService.LoadAsync();
            SelectedStartupSection = _savedPreferences.StartupSection;
            _hasLoadError = false;
        }
        catch (Exception exception) when (IsPreferencesException(exception))
        {
            _savedPreferences = ApplicationPreferences.Default;
            SelectedStartupSection = NavigationSection.Dashboard;
            _hasLoadError = true;
            ShowFeedback(
                "Could not load local preferences. Select a startup section and save to replace the invalid settings.",
                isError: true);
            _errorReporter.Report(exception);
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(CanSavePreferences));
        }

        await profileTask;
    }

    private async Task LoadProfileAsync()
    {
        IsProfileLoading = true;
        ProfileErrorMessage = null;
        try
        {
            Profile = await _memberService.GetCurrentProfileAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Profile = null;
            ProfileErrorMessage = "Could not load your account profile. Showing the information from the current session.";
            _errorReporter.Report(exception);
        }
        finally
        {
            IsProfileLoading = false;
        }
    }

    public async Task SavePreferencesAsync()
    {
        if (!CanSavePreferences)
            return;

        IsSaving = true;
        try
        {
            var preferences = new ApplicationPreferences
            {
                StartupSection = SelectedStartupSection
            };
            await _preferencesService.SaveAsync(preferences);
            _savedPreferences = preferences;
            _hasLoadError = false;
            ShowFeedback("Preferences saved on this computer.", isError: false);
        }
        catch (Exception exception) when (IsPreferencesException(exception))
        {
            ShowFeedback("Could not save preferences. Please try again.", isError: true);
            _errorReporter.Report(exception);
        }
        finally
        {
            IsSaving = false;
            OnPropertyChanged(nameof(CanSavePreferences));
        }
    }

    private void ShowFeedback(string message, bool isError)
    {
        IsFeedbackError = isError;
        FeedbackMessage = message;
    }

    private static bool IsPreferencesException(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or JsonException;
}
