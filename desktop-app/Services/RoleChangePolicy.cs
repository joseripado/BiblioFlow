using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services;

/// <summary>
/// Which roles the current operator may assign to a profile. Mirrors the
/// set_profile_role RPC, which enforces the same rules in the database:
/// admins can assign any role; active librarians can switch a profile between
/// member and librarian, but cannot assign admin, change an admin, or change themselves.
/// </summary>
public static class RoleChangePolicy
{
    private static readonly IReadOnlyList<ProfileRole> AdminAssignable =
        [ProfileRole.Member, ProfileRole.Librarian, ProfileRole.Admin];

    private static readonly IReadOnlyList<ProfileRole> LibrarianAssignable =
        [ProfileRole.Member, ProfileRole.Librarian];

    public static bool IsActiveAdmin(UserSession operatorSession) =>
        operatorSession.Status == ProfileStatus.Active && IsAdminLabel(operatorSession.RoleLabel);

    public static bool IsActiveLibrarian(UserSession operatorSession) =>
        operatorSession.Status == ProfileStatus.Active &&
        string.Equals(operatorSession.RoleLabel, "Librarian", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the operator may change at least some roles.</summary>
    public static bool CanChangeAnyRole(UserSession operatorSession) =>
        IsActiveAdmin(operatorSession) || IsActiveLibrarian(operatorSession);

    public static IReadOnlyList<ProfileRole> GetAssignableRoles(
        UserSession operatorSession,
        MemberProfile target)
    {
        ArgumentNullException.ThrowIfNull(operatorSession);
        ArgumentNullException.ThrowIfNull(target);

        if (IsActiveAdmin(operatorSession))
            return AdminAssignable;

        if (IsActiveLibrarian(operatorSession) &&
            target.Role != ProfileRole.Admin &&
            target.Id != operatorSession.UserId)
        {
            return LibrarianAssignable;
        }

        return [];
    }

    /// <summary>
    /// Throws when the operator may not give <paramref name="role"/> to the profile
    /// <paramref name="targetId"/>. The target's current role is checked by the database.
    /// </summary>
    public static void EnsureCanAssign(UserSession operatorSession, Guid targetId, ProfileRole role)
    {
        ArgumentNullException.ThrowIfNull(operatorSession);
        if (IsActiveAdmin(operatorSession))
            return;
        if (!IsActiveLibrarian(operatorSession))
            throw new UnauthorizedAccessException("Only active library staff can change member roles.");
        if (targetId == operatorSession.UserId)
            throw new InvalidOperationException("You cannot change your own role.");
        if (role is not (ProfileRole.Member or ProfileRole.Librarian))
            throw new UnauthorizedAccessException(LibrarianScopeMessage);
    }

    public const string LibrarianScopeMessage =
        "Librarians can only change roles between member and librarian.";

    private static bool IsAdminLabel(string roleLabel) =>
        string.Equals(roleLabel, "Admin", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(roleLabel, "Administrator", StringComparison.OrdinalIgnoreCase);
}
