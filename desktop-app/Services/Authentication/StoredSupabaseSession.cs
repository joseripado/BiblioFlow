namespace BiblioFlow.Desktop.Services.Authentication;

public sealed record StoredSupabaseSession(
    string AccessToken,
    string RefreshToken,
    DateTimeOffset ExpiresAtUtc,
    Guid UserId,
    string? Email);
