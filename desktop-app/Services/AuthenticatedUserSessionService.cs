using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services;

public sealed class AuthenticatedUserSessionService : IUserSessionService, IAuthenticatedUserSession
{
    private UserSession? _currentOperator;

    public UserSession GetCurrentOperator() =>
        Volatile.Read(ref _currentOperator)
        ?? throw new UnauthorizedAccessException("An authenticated, active profile is required.");

    public void SetAuthenticatedUser(UserSession userSession)
    {
        ArgumentNullException.ThrowIfNull(userSession);
        if (userSession.Status != ProfileStatus.Active ||
            userSession.UserId == Guid.Empty)
        {
            throw new ArgumentException("Only a validated active profile can establish a user session.", nameof(userSession));
        }

        Interlocked.Exchange(ref _currentOperator, userSession);
    }

    public void Clear() => Interlocked.Exchange(ref _currentOperator, null);
}
