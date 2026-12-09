namespace BiblioFlow.Desktop.Models;

public sealed class UserSession
{
    public Guid UserId { get; init; }
    public required string FullName { get; init; }
    public required string RoleLabel { get; init; }
    public required string Email { get; init; }
    public required string Initials { get; init; }
    public ProfileStatus Status { get; init; } = ProfileStatus.Active;
    public string ShiftLabel { get; init; } = "Morning shift";
    public string LibraryBranch { get; init; } = "Central Library - Front Desk 1";
}
