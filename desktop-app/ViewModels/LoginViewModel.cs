using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class LoginViewModel : ObservableObject
{
    private readonly IAuthenticationService _authenticationService;
    private string _email = string.Empty;
    private string? _errorMessage;
    private bool _isBusy;

    public LoginViewModel(IAuthenticationService authenticationService)
    {
        _authenticationService = authenticationService
                                 ?? throw new ArgumentNullException(nameof(authenticationService));
    }

    public event EventHandler? Authenticated;

    public string Email
    {
        get => _email;
        set => SetProperty(ref _email, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
            }
        }
    }

    public bool IsNotBusy => !IsBusy;

    public void SetInitialMessage(string? message) => ErrorMessage = message;

    public async Task SignInAsync(string password, CancellationToken cancellationToken = default)
    {
        if (IsBusy)
            return;

        ErrorMessage = null;
        IsBusy = true;
        try
        {
            var result = await _authenticationService.SignInAsync(
                Email,
                password,
                cancellationToken);
            if (result.Succeeded)
            {
                Authenticated?.Invoke(this, EventArgs.Empty);
                return;
            }

            ErrorMessage = result.ErrorMessage ?? "Sign-in could not be completed.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = "Sign-in was canceled.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
