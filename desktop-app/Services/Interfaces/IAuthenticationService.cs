using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IAuthenticationService
{
    Task<AuthenticationResult> RestoreSessionAsync(CancellationToken cancellationToken = default);
    Task<AuthenticationResult> SignInAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default);
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default);
    Task SignOutAsync(CancellationToken cancellationToken = default);
}
