using System.Globalization;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class MemberDetailsViewModel : ObservableObject
{
    private readonly IMemberService _memberService;
    private readonly IUserFacingErrorReporter _errorReporter;
    private MemberProfile _member = null!;
    private ProfileRole _selectedRole;
    private IReadOnlyList<ProfileRole> _roles = [];
    private bool _isLoading;
    private bool _isSaving;
    private bool _isFeedbackError;
    private string? _feedbackMessage;

    public MemberDetailsViewModel(
        IMemberService memberService,
        IUserFacingErrorReporter errorReporter)
    {
        _memberService = memberService ?? throw new ArgumentNullException(nameof(memberService));
        _errorReporter = errorReporter ?? throw new ArgumentNullException(nameof(errorReporter));
        SaveRoleCommand = new AsyncRelayCommand(SaveRoleAsync, errorReporter: _errorReporter);
        CloseCommand = new RelayCommand(() => RequestClose?.Invoke());
    }

    public MemberProfile Member
    {
        get => _member;
        private set
        {
            if (SetProperty(ref _member, value))
            {
                OnPropertyChanged(nameof(CreatedAtFormatted));
                OnPropertyChanged(nameof(CanSaveRole));
            }
        }
    }

    public ProfileRole SelectedRole
    {
        get => _selectedRole;
        set
        {
            if (SetProperty(ref _selectedRole, value))
                OnPropertyChanged(nameof(CanSaveRole));
        }
    }

    /// <summary>Roles the operator may give this member; empty when it is read-only.</summary>
    public IReadOnlyList<ProfileRole> Roles
    {
        get => _roles;
        private set
        {
            if (SetProperty(ref _roles, value))
            {
                OnPropertyChanged(nameof(CanChangeRoles));
                OnPropertyChanged(nameof(CanSaveRole));
            }
        }
    }
    public bool CanChangeRoles => Roles.Count > 0;
    public bool CanSaveRole =>
        CanChangeRoles && !_isLoading && !_isSaving && _member is not null &&
        SelectedRole != Member.Role;
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
                OnPropertyChanged(nameof(CanSaveRole));
        }
    }
    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (SetProperty(ref _isSaving, value))
                OnPropertyChanged(nameof(CanSaveRole));
        }
    }
    public string? FeedbackMessage
    {
        get => _feedbackMessage;
        private set
        {
            if (SetProperty(ref _feedbackMessage, value))
                OnPropertyChanged(nameof(HasFeedback));
        }
    }
    public bool HasFeedback => !string.IsNullOrWhiteSpace(FeedbackMessage);
    public bool IsFeedbackError
    {
        get => _isFeedbackError;
        private set => SetProperty(ref _isFeedbackError, value);
    }
    public bool RoleChanged { get; private set; }
    public string CreatedAtFormatted => Member.CreatedAt.ToLocalTime().ToString(
        "MMMM d, yyyy",
        CultureInfo.GetCultureInfo("en-US"));
    public ICommand SaveRoleCommand { get; }
    public ICommand CloseCommand { get; }
    public event Action? RequestClose;

    public async Task InitializeAsync(MemberProfile member)
    {
        ArgumentNullException.ThrowIfNull(member);
        IsLoading = true;
        try
        {
            Member = await _memberService.GetMemberByIdAsync(member.Id) ?? member;
            Roles = _memberService.GetAssignableRoles(Member);
            SelectedRole = Member.Role;
        }
        catch (Exception ex)
        {
            _errorReporter.Report(ex);
            IsFeedbackError = true;
            FeedbackMessage = "Could not load the latest member details.";
            Member = member;
            Roles = _memberService.GetAssignableRoles(member);
            SelectedRole = member.Role;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task SaveRoleAsync()
    {
        if (!CanSaveRole)
            return;

        IsSaving = true;
        IsFeedbackError = false;
        FeedbackMessage = null;
        try
        {
            Member = await _memberService.SetMemberRoleAsync(Member.Id, SelectedRole);
            Roles = _memberService.GetAssignableRoles(Member);
            SelectedRole = Member.Role;
            RoleChanged = true;
            FeedbackMessage = "Member role updated successfully.";
        }
        catch (Exception ex)
        {
            _errorReporter.Report(ex);
            IsFeedbackError = true;
            FeedbackMessage = ex switch
            {
                UnauthorizedAccessException => ex.Message,
                KeyNotFoundException => "This member could not be found.",
                InvalidOperationException => ex.Message,
                ArgumentException => "Select a valid member role.",
                _ => "Could not update the member role. Please try again."
            };
        }
        finally
        {
            IsSaving = false;
        }
    }
}
