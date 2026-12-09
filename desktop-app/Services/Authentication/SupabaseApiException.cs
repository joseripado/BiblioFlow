namespace BiblioFlow.Desktop.Services.Authentication;

public enum SupabaseApiFailure
{
    InvalidCredentials,
    InvalidSession,
    NetworkUnavailable,
    ServiceUnavailable,
    InvalidResponse
}

public sealed class SupabaseApiException(
    SupabaseApiFailure failure,
    string message) : Exception(message)
{
    public SupabaseApiFailure Failure { get; } = failure;
}
