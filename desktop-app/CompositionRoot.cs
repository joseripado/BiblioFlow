using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BiblioFlow.Desktop.Dao;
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

        services.AddTransient<LoginViewModel>();
        services.AddTransient<LoanDetailsViewModel>();
        services.AddTransient<ReservationDetailsViewModel>();
        services.AddTransient<SanctionDetailsViewModel>();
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
            // FACTORY pattern: the DAOs are built by DaoFactory, and each Supabase service
            // receives the DAO it needs.
            services.AddSingleton<IDaoFactory>(
                provider => new DaoFactory(provider.GetRequiredService<SupabaseDataRestClient>()));
            services.AddSingleton(provider => new SupabaseBookService(
                provider.GetRequiredService<IDaoFactory>().CreateBookDao(),
                provider.GetRequiredService<IUserSessionService>()));
            services.AddSingleton(provider => new SupabaseCopyService(
                provider.GetRequiredService<IDaoFactory>().CreateCopyDao(),
                provider.GetRequiredService<IUserSessionService>()));
            // Every screen uses its Supabase service. The shared mock registrations of the
            // service interfaces remain only so mock-mode services can still be resolved.
            services.AddSingleton<SupabaseMemberService>();
            services.AddSingleton(provider => new SupabaseLoanService(
                provider.GetRequiredService<IDaoFactory>().CreateLoanDao(),
                provider.GetRequiredService<IUserSessionService>(),
                provider.GetRequiredService<TimeProvider>()));
            services.AddSingleton<IOverdueLoanCountService>(
                provider => provider.GetRequiredService<SupabaseLoanService>());
            services.AddSingleton<SupabaseReservationService>();
            services.AddSingleton<SupabaseSanctionService>();
            services.AddSingleton<SupabaseDashboardService>();
            services.AddSingleton<SupabaseReportService>();
            services.AddSingleton<DashboardViewModel>(provider => new DashboardViewModel(
                provider.GetRequiredService<SupabaseDashboardService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>()));
            services.AddSingleton<ReportsViewModel>(provider => new ReportsViewModel(
                provider.GetRequiredService<SupabaseReportService>(),
                provider.GetRequiredService<ISearchStateService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>()));
            services.AddSingleton<SanctionsViewModel>(provider => new SanctionsViewModel(
                provider.GetRequiredService<SupabaseSanctionService>(),
                provider.GetRequiredService<ISanctionDialogService>(),
                provider.GetRequiredService<ISearchStateService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>()));
            services.AddSingleton<LoansViewModel>(provider => new LoansViewModel(
                provider.GetRequiredService<SupabaseLoanService>(),
                provider.GetRequiredService<ILoanDialogService>(),
                provider.GetRequiredService<ISearchStateService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>()));
            services.AddTransient<LoanEditorViewModel>(provider => new LoanEditorViewModel(
                provider.GetRequiredService<SupabaseLoanService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>()));
            services.AddSingleton<ReservationsViewModel>(provider => new ReservationsViewModel(
                provider.GetRequiredService<SupabaseReservationService>(),
                provider.GetRequiredService<IReservationDialogService>(),
                provider.GetRequiredService<ISearchStateService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>()));
            services.AddTransient<ReservationEditorViewModel>(provider => new ReservationEditorViewModel(
                provider.GetRequiredService<SupabaseReservationService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>()));
            services.AddSingleton<MembersViewModel>(provider => new MembersViewModel(
                provider.GetRequiredService<SupabaseMemberService>(),
                provider.GetRequiredService<IMemberDialogService>(),
                provider.GetRequiredService<ISearchStateService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>()));
            services.AddTransient<MemberDetailsViewModel>(provider => new MemberDetailsViewModel(
                provider.GetRequiredService<SupabaseMemberService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>()));
            services.AddSingleton<SettingsViewModel>(provider => new SettingsViewModel(
                provider.GetRequiredService<IApplicationPreferencesService>(),
                provider.GetRequiredService<IUserSessionService>(),
                provider.GetRequiredService<INavigationCatalogService>(),
                provider.GetRequiredService<IUserFacingErrorReporter>(),
                provider.GetRequiredService<SupabaseMemberService>()));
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
            services.AddSingleton<MembersViewModel>();
            services.AddTransient<MemberDetailsViewModel>();
            services.AddSingleton<LoansViewModel>();
            services.AddTransient<LoanEditorViewModel>();
            services.AddSingleton<ReservationsViewModel>();
            services.AddTransient<ReservationEditorViewModel>();
            services.AddSingleton<SanctionsViewModel>();
            services.AddSingleton<DashboardViewModel>();
            services.AddSingleton<ReportsViewModel>();
            services.AddSingleton<SettingsViewModel>();
        }

        return services.BuildServiceProvider();
    }
}
