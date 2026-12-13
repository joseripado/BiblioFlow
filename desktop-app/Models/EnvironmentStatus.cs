using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Models;

public enum EnvironmentStatusKind
{
    Connected,
    Disconnected,
    Mock
}

/// <summary>
/// Footer indicator describing which backend the signed-in session actually uses.
/// Supabase mode is identified by the authenticated session service, and is only reported as
/// connected while it holds a validated, active Supabase profile.
/// </summary>
public sealed record EnvironmentStatus(EnvironmentStatusKind Kind, string Label, string Detail)
{
    public static EnvironmentStatus FromSession(IUserSessionService userSessionService)
    {
        ArgumentNullException.ThrowIfNull(userSessionService);

        if (userSessionService is not IAuthenticatedUserSession)
        {
            var mockOperator = userSessionService.GetCurrentOperator();
            return new EnvironmentStatus(
                EnvironmentStatusKind.Mock,
                "Local environment - Mock",
                mockOperator.LibraryBranch);
        }

        UserSession session;
        try
        {
            session = userSessionService.GetCurrentOperator();
        }
        catch (UnauthorizedAccessException)
        {
            return Disconnected();
        }

        return session.UserId != Guid.Empty && session.Status == ProfileStatus.Active
            ? new EnvironmentStatus(EnvironmentStatusKind.Connected, "Supabase Connected", $"Signed in as {session.RoleLabel}")
            : Disconnected();
    }

    private static EnvironmentStatus Disconnected() =>
        new(EnvironmentStatusKind.Disconnected, "Supabase Not Connected", "Sign in to connect");
}
