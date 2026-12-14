namespace BiblioFlow.Desktop.Models;

/// <summary>
/// Data needed to register a new library member account.
/// The password is the member's initial sign-in password.
/// </summary>
public sealed record NewMemberRequest(string FullName, string Email, string Password)
{
    public const int MinimumPasswordLength = 6;

    public override string ToString() => $"{nameof(NewMemberRequest)} {{ FullName = {FullName}, Email = {Email} }}";
}
