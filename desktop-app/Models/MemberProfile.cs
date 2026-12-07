namespace BiblioFlow.Desktop.Models;

public enum ProfileRole
{
    Member,
    Librarian,
    Admin
}

public enum ProfileStatus
{
    Active,
    Sanctioned,
    Deregistered
}

public sealed class MemberProfile
{
    public Guid Id { get; init; }
    public required string FullName { get; init; }
    public string? Email { get; init; }
    public ProfileRole Role { get; init; }
    public ProfileStatus Status { get; init; }
    public DateTime CreatedAt { get; init; }

    public string EmailDisplay => string.IsNullOrWhiteSpace(Email) ? "—" : Email;
    public string RoleLabel => Role switch
    {
        ProfileRole.Member => "Member",
        ProfileRole.Librarian => "Librarian",
        ProfileRole.Admin => "Admin",
        _ => "Member"
    };
    public string StatusLabel => Status switch
    {
        ProfileStatus.Active => "Active",
        ProfileStatus.Sanctioned => "Sanctioned",
        ProfileStatus.Deregistered => "Deregistered",
        _ => "Active"
    };
}

public sealed record MemberFilterOption<T>(string Label, T Value);
