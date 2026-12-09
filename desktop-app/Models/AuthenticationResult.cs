namespace BiblioFlow.Desktop.Models;

public sealed record AuthenticationResult(bool Succeeded, string? ErrorMessage = null)
{
    public static AuthenticationResult Success { get; } = new(true);
    public static AuthenticationResult Failure(string? errorMessage = null) => new(false, errorMessage);
}
