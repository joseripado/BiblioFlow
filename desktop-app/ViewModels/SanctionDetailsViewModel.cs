using System.Globalization;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class SanctionDetailsViewModel : ObservableObject
{
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");
    private SanctionListItem? _sanction;

    public SanctionListItem Sanction
    {
        get => _sanction ?? throw new InvalidOperationException(
            "Sanction details have not been initialized.");
        private set
        {
            if (SetProperty(ref _sanction, value))
            {
                OnPropertyChanged(nameof(LoanDateFormatted));
                OnPropertyChanged(nameof(DueDateFormatted));
                OnPropertyChanged(nameof(ReturnDateFormatted));
            }
        }
    }

    public string LoanDateFormatted => Sanction.LoanDate.ToString("MMMM d, yyyy", EnglishCulture);
    public string DueDateFormatted => Sanction.DueDate.ToString("MMMM d, yyyy", EnglishCulture);
    public string ReturnDateFormatted =>
        Sanction.ReturnDate?.ToString("MMMM d, yyyy", EnglishCulture) ?? "Not returned";

    public ICommand CloseCommand { get; }
    public event Action? RequestClose;

    public SanctionDetailsViewModel()
    {
        CloseCommand = new RelayCommand(() => RequestClose?.Invoke());
    }

    public void Initialize(SanctionListItem sanction)
    {
        Sanction = sanction ?? throw new ArgumentNullException(nameof(sanction));
    }
}
