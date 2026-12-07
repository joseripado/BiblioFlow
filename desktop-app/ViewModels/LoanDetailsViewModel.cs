using System.Globalization;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class LoanDetailsViewModel : ObservableObject
{
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");
    private LoanListItem? _loan;

    public LoanDetailsViewModel()
    {
        CloseCommand = new RelayCommand(() => RequestClose?.Invoke(LoanDetailsAction.Closed));
        RegisterReturnCommand = new RelayCommand(
            () => RequestClose?.Invoke(LoanDetailsAction.ReturnRequested),
            () => CanRegisterReturn);
    }

    public LoanListItem Loan
    {
        get => _loan ?? throw new InvalidOperationException("Loan details have not been initialized.");
        private set
        {
            if (SetProperty(ref _loan, value))
            {
                OnPropertyChanged(nameof(CanRegisterReturn));
                OnPropertyChanged(nameof(LoanDateFormatted));
                OnPropertyChanged(nameof(DueDateFormatted));
                OnPropertyChanged(nameof(ReturnDateFormatted));
                RegisterReturnCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool CanRegisterReturn => _loan is not null && _loan.Status != LoanStatus.Returned;
    public string LoanDateFormatted => Loan.LoanDate.ToString("MMMM d, yyyy", EnglishCulture);
    public string DueDateFormatted => Loan.DueDate.ToString("MMMM d, yyyy", EnglishCulture);
    public string ReturnDateFormatted => Loan.ReturnDate?.ToString("MMMM d, yyyy", EnglishCulture) ?? "Not returned";
    public ICommand CloseCommand { get; }
    public RelayCommand RegisterReturnCommand { get; }
    public event Action<LoanDetailsAction>? RequestClose;

    public void Initialize(LoanListItem loan)
    {
        Loan = loan ?? throw new ArgumentNullException(nameof(loan));
    }
}
