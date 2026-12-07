using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;
using System.Globalization;
using System.Windows.Input;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class CopyDetailsViewModel : ObservableObject
{
    public CopyDetailsViewModel(BookCopy copy)
    {
        Copy = copy ?? throw new ArgumentNullException(nameof(copy));
        EditCommand = new RelayCommand(() =>
            RequestClose?.Invoke(CopyDetailsAction.EditRequested));
        CloseCommand = new RelayCommand(() =>
            RequestClose?.Invoke(CopyDetailsAction.Closed));
    }

    public BookCopy Copy { get; }
    public string CreatedAtFormatted => Copy.CreatedAt.ToString("MM/dd/yyyy h:mm tt",
        CultureInfo.GetCultureInfo("en-US"));
    public string UpdatedAtFormatted => Copy.UpdatedAt.ToString("MM/dd/yyyy h:mm tt",
        CultureInfo.GetCultureInfo("en-US"));
    public ICommand EditCommand { get; }
    public ICommand CloseCommand { get; }
    public event Action<CopyDetailsAction>? RequestClose;
}
