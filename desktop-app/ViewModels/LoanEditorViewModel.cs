using System.Collections.ObjectModel;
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
    private DateTime? _loanDate = DateTime.Today;
    private DateTime? _dueDate = DateTime.Today.AddDays(14);
    private string? _errorMessage;
    private bool _isLoading;
    private bool _isSaving;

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
    public string DialogSubtitle => "Select an active member, an available copy and the loan dates.";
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

    public DateTime? LoanDate
    {
        get => _loanDate;
        set
        {
            if (SetProperty(ref _loanDate, value))
            {
                ClearError();
                UpdateCanSave();
            }
        }
    }

    public DateTime? DueDate
    {
        get => _dueDate;
        set
        {
            if (SetProperty(ref _dueDate, value))
            {
                ClearError();
                UpdateCanSave();
            }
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
            var copiesTask = _loanService.GetAvailableCopiesAsync();
            await Task.WhenAll(membersTask, copiesTask);

            Members.Clear();
            foreach (var member in membersTask.Result)
                Members.Add(member);
            AvailableCopies.Clear();
            foreach (var copy in copiesTask.Result)
                AvailableCopies.Add(copy);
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
        if (!LoanDate.HasValue)
        {
            ErrorMessage = "A loan date is required.";
            return;
        }
        if (!DueDate.HasValue)
        {
            ErrorMessage = "A due date is required.";
            return;
        }
        if (DueDate.Value < LoanDate.Value)
        {
            ErrorMessage = "The due date cannot be earlier than the loan date.";
            return;
        }

        IsSaving = true;
        try
        {
            SavedLoan = await _loanService.CreateLoanAsync(
                SelectedMember.Id,
                SelectedCopy.Id,
                LoanDate.Value,
                DueDate.Value);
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

    private void ClearError()
    {
        if (HasError)
            ErrorMessage = null;
    }

    private void UpdateCanSave()
    {
        OnPropertyChanged(nameof(CanSave));
        if (SaveCommand is AsyncRelayCommand command)
            command.NotifyCanExecuteChanged();
    }
}
