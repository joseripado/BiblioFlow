using System.Net.Mail;
using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services;

public static class MemberRequestValidation
{
    public const int MaximumFullNameLength = 200;

    /// <summary>Validates a new member request and returns its normalized name and email.</summary>
    public static (string FullName, string Email) Validate(NewMemberRequest? request)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Messages are shown to staff as-is, so no parameter name is attached.

        var fullName = request.FullName?.Trim() ?? string.Empty;
        if (fullName.Length == 0)
            throw new ArgumentException("The full name is required.");
        if (fullName.Length > MaximumFullNameLength)
            throw new ArgumentException(
                $"The full name cannot exceed {MaximumFullNameLength} characters.");

        var email = request.Email?.Trim() ?? string.Empty;
        if (!IsValidEmail(email))
            throw new ArgumentException("Enter a valid email address.");

        if (string.IsNullOrEmpty(request.Password) ||
            request.Password.Length < NewMemberRequest.MinimumPasswordLength)
        {
            throw new ArgumentException(
                $"The password must have at least {NewMemberRequest.MinimumPasswordLength} characters.");
        }

        return (fullName, email.ToLowerInvariant());
    }

    public static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Any(char.IsWhiteSpace))
            return false;
        try
        {
            var address = new MailAddress(email);
            return string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase) &&
                   address.Host.Contains('.');
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
