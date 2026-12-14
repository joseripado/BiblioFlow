using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class MemberEditorViewModel : ObservableObject
{
    private readonly IMemberService _memberService;
    private string _fullName = string.Empty;
    private string _email = string.Empty;
    private string _password = string.Empty;
    private string _confirmPassword = string.Empty;
    private string? _errorMessage;
    private bool _isSaving;

    public MemberEditorViewModel(IMemberService memberService)
    {
        _memberService = memberService ?? throw new ArgumentNullException(nameof(memberService));
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsSaving);
        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(false));
    }

    public string DialogTitle => "Add Member";
    public string DialogSubtitle =>
        "Create a library account. The member can sign in with this email and initial password.";
    public string SaveButtonText => "Add Member";
    public string PasswordHint =>
        $"At least {NewMemberRequest.MinimumPasswordLength} characters. Share it with the member securely.";
    public MemberProfile? CreatedMember { get; private set; }
    public event Action<bool>? RequestClose;
    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public string FullName
    {
        get => _fullName;
        set
        {
            if (SetProperty(ref _fullName, value ?? string.Empty))
                ClearError();
        }
    }

    public string Email
    {
        get => _email;
        set
        {
            if (SetProperty(ref _email, value ?? string.Empty))
                ClearError();
        }
    }

    // Passwords are pushed from the view's PasswordBox controls; they are never bound or displayed.
    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value ?? string.Empty))
                ClearError();
        }
    }

    public string ConfirmPassword
    {
        get => _confirmPassword;
        set
        {
            if (SetProperty(ref _confirmPassword, value ?? string.Empty))
                ClearError();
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

    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (SetProperty(ref _isSaving, value) && SaveCommand is AsyncRelayCommand command)
                command.NotifyCanExecuteChanged();
        }
    }

    public async Task SaveAsync()
    {
        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(FullName))
        {
            ErrorMessage = "The full name is required.";
            return;
        }
        if (!MemberRequestValidation.IsValidEmail(Email.Trim()))
        {
            ErrorMessage = "Enter a valid email address.";
            return;
        }
        if (Password.Length < NewMemberRequest.MinimumPasswordLength)
        {
            ErrorMessage =
                $"The password must have at least {NewMemberRequest.MinimumPasswordLength} characters.";
            return;
        }
        if (!string.Equals(Password, ConfirmPassword, StringComparison.Ordinal))
        {
            ErrorMessage = "The passwords do not match.";
            return;
        }

        try
        {
            IsSaving = true;
            CreatedMember = await _memberService.CreateMemberAsync(
                new NewMemberRequest(FullName.Trim(), Email.Trim(), Password));
            RequestClose?.Invoke(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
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
}
