using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class LoanEditorViewModel : ObservableObject
{
    private readonly ILoanService _loanService;
    private readonly IUserFacingErrorReporter _errorReporter;
    private MemberProfile? _selectedMember;
    private BookCopy? _selectedCopy;
    private string? _errorMessage;
    private bool _isLoading;
    private bool _isSaving;
    private int _heldForReservationsCount;

    public LoanEditorViewModel(ILoanService loanService, IUserFacingErrorReporter errorReporter)
    {
        _loanService = loanService ?? throw new ArgumentNullException(nameof(loanService));
        _errorReporter = errorReporter ?? throw new ArgumentNullException(nameof(errorReporter));
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => CanSave, _errorReporter);
        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(null));
    }

    public ObservableCollection<MemberProfile> Members { get; } = [];
    public ObservableCollection<BookCopy> AvailableCopies { get; } = [];
    public string DialogTitle => "Create Loan";
    public string DialogSubtitle => "Select an active member and an available copy.";
    public string LoanDatePreview => "Today, when the loan is created";
    public string DueDatePreview =>
        DateTime.Today.AddDays(LoanPolicy.LoanPeriodDays).ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
    public string LoanPeriodNotice =>
        $"Loan dates are assigned by the library system. Every loan is due {LoanPolicy.LoanPeriodDays} days after it is created.";
    public string SaveButtonText => "Create Loan";
    public Loan? SavedLoan { get; private set; }
    public event Action<Loan?>? RequestClose;
    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public MemberProfile? SelectedMember
    {
        get => _selectedMember;
        set
        {
            if (SetProperty(ref _selectedMember, value))
                UpdateCanSave();
        }
    }

    public BookCopy? SelectedCopy
    {
        get => _selectedCopy;
        set
        {
            if (SetProperty(ref _selectedCopy, value))
                UpdateCanSave();
        }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasMembers => Members.Count > 0;
    public bool HasAvailableCopies => AvailableCopies.Count > 0;

    /// <summary>Available copies not offered because their book has outstanding reservations.</summary>
    public int HeldForReservationsCount
    {
        get => _heldForReservationsCount;
        private set
        {
            if (SetProperty(ref _heldForReservationsCount, value))
            {
                OnPropertyChanged(nameof(HasCopiesHeldForReservations));
                OnPropertyChanged(nameof(HeldForReservationsNotice));
            }
        }
    }

    public bool HasCopiesHeldForReservations => HeldForReservationsCount > 0;
    public string HeldForReservationsNotice => HeldForReservationsCount == 1
        ? "1 available copy is not listed because its book has reservations waiting. Complete the reservation pickup from Reservations."
        : $"{HeldForReservationsCount} available copies are not listed because their books have reservations waiting. Complete the reservation pickups from Reservations.";
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
                UpdateCanSave();
        }
    }
    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (SetProperty(ref _isSaving, value))
                UpdateCanSave();
        }
    }
    public bool CanSave =>
        !IsLoading && !IsSaving && HasMembers && HasAvailableCopies &&
        SelectedMember is not null && SelectedCopy is not null;

    public async Task InitializeAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var membersTask = _loanService.GetEligibleMembersAsync();
            var copiesTask = _loanService.GetLoanableCopiesAsync();
            await Task.WhenAll(membersTask, copiesTask);

            Members.Clear();
            foreach (var member in membersTask.Result)
                Members.Add(member);
            AvailableCopies.Clear();
            foreach (var copy in copiesTask.Result.Copies)
                AvailableCopies.Add(copy);
            HeldForReservationsCount = copiesTask.Result.HeldForReservationsCount;
            OnPropertyChanged(nameof(HasMembers));
            OnPropertyChanged(nameof(HasAvailableCopies));
            SelectedMember = Members.FirstOrDefault();
            SelectedCopy = AvailableCopies.FirstOrDefault();
        }
        catch (Exception ex)
        {
            ErrorMessage = "Could not load active members and available copies. Please try again.";
            _errorReporter.Report(ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task SaveAsync()
    {
        ErrorMessage = null;
        if (SelectedMember is null)
        {
            ErrorMessage = "Select an active member.";
            return;
        }
        if (SelectedCopy is null)
        {
            ErrorMessage = "Select an available physical copy.";
            return;
        }

        IsSaving = true;
        try
        {
            SavedLoan = await _loanService.CreateLoanAsync(
                SelectedMember.Id,
                SelectedCopy.Id);
            RequestClose?.Invoke(SavedLoan);
        }
        catch (Exception ex) when (
            ex is ArgumentException or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException)
        {
            ErrorMessage = ex.Message;
        }
        catch (Exception ex)
        {
            _errorReporter.Report(ex);
            ErrorMessage = "Could not create the loan. Please try again.";
        }
        finally
        {
            IsSaving = false;
        }
    }

    private void UpdateCanSave()
    {
        OnPropertyChanged(nameof(CanSave));
        if (SaveCommand is AsyncRelayCommand command)
            command.NotifyCanExecuteChanged();
    }
}
