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
        var overview = navigationService.GetModuleOverview(section);
        return new SectionPlaceholderViewModel(overview, navigateAction);
    }
}
