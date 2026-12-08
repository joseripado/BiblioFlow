using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels;
using BiblioFlow.Desktop.ViewModels.Base;
using Microsoft.Extensions.DependencyInjection;

namespace BiblioFlow.Desktop.Services;

public sealed class NavigationViewModelFactory(
    INavigationCatalogService navigationService,
    IServiceProvider serviceProvider) : INavigationViewModelFactory
{
    public ViewModelBase CreatePlaceholder(NavigationSection section, Action<NavigationSection> navigateAction)
    {
        if (section == NavigationSection.Copies)
            return serviceProvider.GetRequiredService<CopiesViewModel>();
        if (section == NavigationSection.Members)
            return serviceProvider.GetRequiredService<MembersViewModel>();
        if (section == NavigationSection.Loans)
            return serviceProvider.GetRequiredService<LoansViewModel>();
        if (section == NavigationSection.Reservations)
            return serviceProvider.GetRequiredService<ReservationsViewModel>();
        if (section == NavigationSection.Sanctions)
            return serviceProvider.GetRequiredService<SanctionsViewModel>();
        if (section == NavigationSection.Reports)
            return serviceProvider.GetRequiredService<ReportsViewModel>();
        if (section == NavigationSection.Settings)
            return serviceProvider.GetRequiredService<SettingsViewModel>();
        var overview = navigationService.GetModuleOverview(section);
        return new SectionPlaceholderViewModel(overview, navigateAction);
    }
}
