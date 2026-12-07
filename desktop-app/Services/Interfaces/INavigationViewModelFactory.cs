using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface INavigationViewModelFactory
{
    ViewModelBase CreatePlaceholder(NavigationSection section, Action<NavigationSection> navigateAction);
}
