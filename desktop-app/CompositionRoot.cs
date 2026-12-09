using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.Services.Mock;
using BiblioFlow.Desktop.ViewModels;

namespace BiblioFlow.Desktop;

public static class CompositionRoot
{
    public static ServiceProvider Build(string? applicationSettingsPath = null)
        => BuildCore(applicationSettingsPath, null);

    public static ServiceProvider BuildForSupabase(SupabaseConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return BuildCore(null, configuration);
    }

    private static ServiceProvider BuildCore(
        string? applicationSettingsPath,
        SupabaseConfiguration? supabaseConfiguration)
    {
        var services = new ServiceCollection();

        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Warning);
            builder.AddDebug();
        });
        services.AddSingleton<TimeProvider>(TimeProvider.System);

        services.AddSingleton<IBookService, MockBookService>();
        services.AddSingleton<IUserSessionService, MockUserSessionService>();
        services.AddSingleton<IApplicationPreferencesService>(
            _ => new LocalApplicationPreferencesService(applicationSettingsPath));
        services.AddSingleton<INavigationCatalogService, MockNavigationCatalogService>();
        services.AddSingleton<IDashboardService, MockDashboardService>();
        services.AddSingleton<IBookDialogService, WpfBookDialogService>();
        services.AddSingleton<ICopyService, MockCopyService>();
        services.AddSingleton<ICopyDialogService, WpfCopyDialogService>();
        services.AddSingleton<IMemberService, MockMemberService>();
        services.AddSingleton<IMemberDialogService, WpfMemberDialogService>();
        services.AddSingleton<ILoanService, MockLoanService>();
        services.AddSingleton<ILoanDialogService, WpfLoanDialogService>();
        services.AddSingleton<IReservationService, MockReservationService>();
        services.AddSingleton<IReservationDialogService, WpfReservationDialogService>();
        services.AddSingleton<MockSanctionStore>();
        services.AddSingleton<ISanctionService, MockSanctionService>();
        services.AddSingleton<ISanctionDialogService, WpfSanctionDialogService>();
        services.AddSingleton<IReportService, MockReportService>();
        services.AddSingleton<ISearchStateService, SearchStateService>();
        services.AddSingleton<IUserFacingErrorReporter, UserFacingErrorReporter>();
        services.AddSingleton<INavigationViewModelFactory, NavigationViewModelFactory>();

        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<MembersViewModel>();
        services.AddSingleton<LoansViewModel>();
        services.AddSingleton<ReservationsViewModel>();
        services.AddSingleton<SanctionsViewModel>();
        services.AddSingleton<ReportsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddTransient<LoginViewModel>();
        services.AddTransient<LoanEditorViewModel>();
        services.AddTransient<LoanDetailsViewModel>();
        services.AddTransient<ReservationEditorViewModel>();
        services.AddTransient<ReservationDetailsViewModel>();
        services.AddTransient<SanctionDetailsViewModel>();
        services.AddTransient<MemberDetailsViewModel>();
        services.AddTransient<MainWindowViewModel>();

        if (supabaseConfiguration is not null)
        {
            services.AddSingleton(supabaseConfiguration);
            services.AddSingleton(_ => new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(30)
            });
            services.AddSingleton<ISupabaseAuthApi, SupabaseRestClient>();
            services.AddSingleton<ISecureTokenStorage, WindowsDpapiTokenStorage>();
            services.AddSingleton<AuthenticatedUserSessionService>();
            services.AddSingleton<IAuthenticatedUserSession>(
                provider => provider.GetRequiredService<AuthenticatedUserSessionService>());
            services.AddSingleton<IUserSessionService>(
                provider => provider.GetRequiredService<AuthenticatedUserSessionService>());
            services.AddSingleton<IAuthenticationService, SupabaseAuthenticationService>();
            services.AddSingleton<SupabaseDataRestClient>();
            services.AddSingleton<SupabaseBookService>();
            services.AddSingleton<SupabaseCopyService>();
            services.AddSingleton<CatalogViewModel>(provider => new CatalogViewModel(
                provider.GetRequiredService<SupabaseBookService>(),
                provider.GetRequiredService<IBookDialogService>(),
                provider.GetRequiredService<ISearchStateService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>(),
                provider.GetRequiredService<SupabaseCopyService>()));
            services.AddSingleton<CopiesViewModel>(provider => new CopiesViewModel(
                provider.GetRequiredService<SupabaseCopyService>(),
                provider.GetRequiredService<ICopyDialogService>(),
                provider.GetRequiredService<SupabaseBookService>(),
                provider.GetRequiredService<ISearchStateService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>()));
        }
        else
        {
            services.AddSingleton<CatalogViewModel>();
            services.AddSingleton<CopiesViewModel>();
        }

        return services.BuildServiceProvider();
    }
}
