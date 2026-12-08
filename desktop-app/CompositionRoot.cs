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
        services.AddSingleton<CatalogViewModel>();
        services.AddSingleton<CopiesViewModel>();
        services.AddSingleton<MembersViewModel>();
        services.AddSingleton<LoansViewModel>();
        services.AddSingleton<ReservationsViewModel>();
        services.AddSingleton<SanctionsViewModel>();
        services.AddSingleton<ReportsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddTransient<LoanEditorViewModel>();
        services.AddTransient<LoanDetailsViewModel>();
        services.AddTransient<ReservationEditorViewModel>();
        services.AddTransient<ReservationDetailsViewModel>();
        services.AddTransient<SanctionDetailsViewModel>();
        services.AddTransient<MemberDetailsViewModel>();
        services.AddSingleton<MainWindowViewModel>();

        return services.BuildServiceProvider();
    }
}
