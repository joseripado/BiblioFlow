using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface INavigationCatalogService
{
    IReadOnlyList<NavigationItem> GetNavigationItems();
    ProvisionalModuleInfo GetModuleOverview(NavigationSection section);
}
