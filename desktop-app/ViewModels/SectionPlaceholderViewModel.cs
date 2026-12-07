using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class SectionPlaceholderViewModel : ViewModelBase
{
    public SectionPlaceholderViewModel(
        ProvisionalModuleInfo moduleInfo,
        Action<NavigationSection> navigateAction)
    {
        ModuleInfo = moduleInfo ?? throw new ArgumentNullException(nameof(moduleInfo));
        Title = moduleInfo.Title;
        ReturnToDashboardCommand = new RelayCommand(() => navigateAction(NavigationSection.Dashboard));
    }

    public ProvisionalModuleInfo ModuleInfo { get; }
    public ICommand ReturnToDashboardCommand { get; }
}
