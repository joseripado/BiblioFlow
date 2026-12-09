using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Authentication;
using BiblioFlow.Desktop.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace BiblioFlow.Desktop.Services;

public sealed class SupabaseAuthenticationService : IAuthenticationService
{
    private static readonly TimeSpan RefreshWindow = TimeSpan.FromMinutes(1);

    private readonly ISupabaseAuthApi _authApi;
    private readonly ISecureTokenStorage _tokenStorage;
    private readonly IAuthenticatedUserSession _userSession;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SupabaseAuthenticationService> _logger;
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private StoredSupabaseSession? _session;

    public SupabaseAuthenticationService(
        ISupabaseAuthApi authApi,
        ISecureTokenStorage tokenStorage,
        IAuthenticatedUserSession userSession,
        TimeProvider timeProvider,
        ILogger<SupabaseAuthenticationService> logger)
    {
        _authApi = authApi ?? throw new ArgumentNullException(nameof(authApi));
        _tokenStorage = tokenStorage ?? throw new ArgumentNullException(nameof(tokenStorage));
        _userSession = userSession ?? throw new ArgumentNullException(nameof(userSession));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<AuthenticationResult> RestoreSessionAsync(
        CancellationToken cancellationToken = default)
    {
        await _sessionGate.WaitAsync(cancellationToken);
        try
        {
            _session = null;
            _userSession.Clear();

            var storedSession = await _tokenStorage.ReadAsync(cancellationToken);
            if (storedSession is null)
                return AuthenticationResult.Failure();

            var session = storedSession;
            if (session.ExpiresAtUtc <= _timeProvider.GetUtcNow().Add(RefreshWindow))
                session = await RefreshAndPersistAsync(session, cancellationToken);

            var profile = await _authApi.GetProfileAsync(
                session.UserId,
                session.AccessToken,
                cancellationToken);
            var profileResult = CreateUserSession(profile, session);
            if (!profileResult.Succeeded)
            {
                await ClearSessionAsync(cancellationToken);
                return AuthenticationResult.Failure(profileResult.ErrorMessage);
            }

            _session = session;
            _userSession.SetAuthenticatedUser(profileResult.UserSession!);
            return AuthenticationResult.Success;
        }
        catch (SupabaseApiException exception)
        {
            if (exception.Failure == SupabaseApiFailure.InvalidSession)
            {
                await ClearSessionAsync(cancellationToken);
                return AuthenticationResult.Failure(
                    "Your saved session is no longer valid. Please sign in again.");
            }

            _logger.LogWarning(
                "Could not restore the Supabase session. Failure category: {Failure}.",
                exception.Failure);
            return AuthenticationResult.Failure(GetRestoreFailureMessage(exception.Failure));
        }
        catch (Exception exception) when (IsStorageException(exception))
        {
            _logger.LogError(
                "Could not access protected session storage. Failure type: {FailureType}.",
                exception.GetType().Name);
            return AuthenticationResult.Failure(
                "Secure session storage is unavailable. Check this computer's permissions and try again.");
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    public async Task<AuthenticationResult> SignInAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = email?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedEmail) ||
            !normalizedEmail.Contains('@', StringComparison.Ordinal) ||
            normalizedEmail.Length > 254)
        {
            return AuthenticationResult.Failure("Enter a valid email address.");
        }

        if (string.IsNullOrEmpty(password))
            return AuthenticationResult.Failure("Enter your password.");
        if (password.Length > 4096)
            return AuthenticationResult.Failure("The password is too long.");

        await _sessionGate.WaitAsync(cancellationToken);
        StoredSupabaseSession? pendingSession = null;
        try
        {
            _session = null;
            _userSession.Clear();

            var session = pendingSession = await _authApi.SignInAsync(
                normalizedEmail,
                password,
                cancellationToken);
            SupabaseProfile? profile;
            try
            {
                profile = await _authApi.GetProfileAsync(
                    session.UserId,
                    session.AccessToken,
                    cancellationToken);
            }
            catch (SupabaseApiException exception)
            {
                await SignOutBestEffortAsync(session.AccessToken, cancellationToken);
                return AuthenticationResult.Failure(GetSignInFailureMessage(exception.Failure));
            }

            var profileResult = CreateUserSession(profile, session);
            if (!profileResult.Succeeded)
            {
                await SignOutBestEffortAsync(session.AccessToken, cancellationToken);
                return AuthenticationResult.Failure(profileResult.ErrorMessage);
            }

            await _tokenStorage.SaveAsync(session, cancellationToken);
            _session = session;
            _userSession.SetAuthenticatedUser(profileResult.UserSession!);
            return AuthenticationResult.Success;
        }
        catch (SupabaseApiException exception)
        {
            return AuthenticationResult.Failure(GetSignInFailureMessage(exception.Failure));
        }
        catch (Exception exception) when (IsStorageException(exception))
        {
            if (pendingSession is not null)
                await SignOutBestEffortAsync(pendingSession.AccessToken, cancellationToken);
            _logger.LogError(
                "Could not persist the protected session. Failure type: {FailureType}.",
                exception.GetType().Name);
            return AuthenticationResult.Failure(
                "The session could not be saved securely on this computer. Check permissions and try again.");
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        await _sessionGate.WaitAsync(cancellationToken);
        try
        {
            var session = _session
                ?? throw new UnauthorizedAccessException("Sign in is required to access Supabase.");
            if (session.ExpiresAtUtc <= _timeProvider.GetUtcNow().Add(RefreshWindow))
            {
                try
                {
                    session = await RefreshAndPersistAsync(session, cancellationToken);
                    _session = session;
                    var refreshedProfile = await _authApi.GetProfileAsync(
                        session.UserId,
                        session.AccessToken,
                        cancellationToken);
                    var profileResult = CreateUserSession(refreshedProfile, session);
                    if (!profileResult.Succeeded)
                    {
                        await ClearSessionAsync(cancellationToken);
                        throw new UnauthorizedAccessException(
                            profileResult.ErrorMessage ?? "The account profile is no longer active.");
                    }

                    _userSession.SetAuthenticatedUser(profileResult.UserSession!);
                }
                catch (SupabaseApiException exception) when (
                    exception.Failure == SupabaseApiFailure.InvalidSession)
                {
                    await ClearSessionAsync(cancellationToken);
                    throw new UnauthorizedAccessException(
                        "The Supabase session expired. Sign in again.");
                }
            }

            return session.AccessToken;
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        await _sessionGate.WaitAsync(cancellationToken);
        try
        {
            var session = _session;
            _session = null;
            _userSession.Clear();
            await _tokenStorage.ClearAsync(cancellationToken);

            if (session is not null)
                await SignOutBestEffortAsync(session.AccessToken, cancellationToken);
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    private async Task<StoredSupabaseSession> RefreshAndPersistAsync(
        StoredSupabaseSession session,
        CancellationToken cancellationToken)
    {
        var refreshed = await _authApi.RefreshAsync(session, cancellationToken);
        await _tokenStorage.SaveAsync(refreshed, cancellationToken);
        return refreshed;
    }

    private async Task ClearSessionAsync(CancellationToken cancellationToken)
    {
        _session = null;
        _userSession.Clear();
        await _tokenStorage.ClearAsync(cancellationToken);
    }

    private async Task SignOutBestEffortAsync(
        string accessToken,
        CancellationToken cancellationToken)
    {
        try
        {
            await _authApi.SignOutAsync(accessToken, cancellationToken);
        }
        catch (SupabaseApiException exception)
        {
            _logger.LogWarning(
                "Remote sign-out could not be completed. Failure category: {Failure}.",
                exception.Failure);
        }
    }

    private static ProfileValidationResult CreateUserSession(
        SupabaseProfile? profile,
        StoredSupabaseSession session)
    {
        if (profile is null)
        {
            return ProfileValidationResult.Failure(
                "No profile is associated with this account. Contact a library administrator.");
        }

        if (profile.Id != session.UserId)
        {
            return ProfileValidationResult.Failure(
                "The account profile could not be validated. Access is denied.");
        }

        if (profile.Status != ProfileStatus.Active)
        {
            return ProfileValidationResult.Failure(
                "This account is not active. Contact a library administrator.");
        }

        if (string.IsNullOrWhiteSpace(profile.FullName))
        {
            return ProfileValidationResult.Failure(
                "The account profile is incomplete. Contact a library administrator.");
        }

        var roleLabel = profile.Role switch
        {
            ProfileRole.Member => "Member",
            ProfileRole.Librarian => "Librarian",
            ProfileRole.Admin => "Admin",
            _ => null
        };
        if (roleLabel is null)
        {
            return ProfileValidationResult.Failure(
                "This account has an unsupported role. Access is denied.");
        }

        var initials = string.Concat(
            profile.FullName
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Take(2)
                .Select(part => char.ToUpperInvariant(part[0])));
        if (initials.Length == 0)
            initials = "U";

        return ProfileValidationResult.Success(new UserSession
        {
            UserId = profile.Id,
            FullName = profile.FullName,
            RoleLabel = roleLabel,
            Email = profile.Email ?? session.Email ?? "Not provided",
            Initials = initials,
            Status = profile.Status,
            ShiftLabel = "Signed in",
            LibraryBranch = "Not configured"
        });
    }

    private static bool IsStorageException(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or CryptographicException or JsonException;

    private static string GetSignInFailureMessage(SupabaseApiFailure failure) => failure switch
    {
        SupabaseApiFailure.InvalidCredentials => "The email or password is incorrect.",
        SupabaseApiFailure.NetworkUnavailable => "Could not connect to Supabase. Check your connection and try again.",
        SupabaseApiFailure.InvalidSession => "The account session could not be validated. Please sign in again.",
        SupabaseApiFailure.InvalidResponse => "Supabase returned an invalid response. Please try again.",
        _ => "Supabase authentication is temporarily unavailable. Please try again."
    };

    private static string GetRestoreFailureMessage(SupabaseApiFailure failure) => failure switch
    {
        SupabaseApiFailure.NetworkUnavailable =>
            "Could not verify the saved session. Check your connection and try signing in again.",
        SupabaseApiFailure.InvalidResponse =>
            "The saved session could not be validated. Please sign in again.",
        _ => "Supabase is temporarily unavailable. Check your connection and try again."
    };

    private sealed record ProfileValidationResult(
        bool Succeeded,
        UserSession? UserSession,
        string? ErrorMessage)
    {
        public static ProfileValidationResult Success(UserSession session) =>
            new(true, session, null);

        public static ProfileValidationResult Failure(string message) =>
            new(false, null, message);
    }
}
