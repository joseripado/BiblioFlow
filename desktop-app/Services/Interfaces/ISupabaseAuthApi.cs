using BiblioFlow.Desktop.Services.Authentication;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface ISupabaseAuthApi
{
    Task<StoredSupabaseSession> SignInAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default);
    Task<StoredSupabaseSession> RefreshAsync(
        StoredSupabaseSession session,
        CancellationToken cancellationToken = default);
    Task SignOutAsync(string accessToken, CancellationToken cancellationToken = default);
    Task<SupabaseProfile?> GetProfileAsync(
        Guid userId,
        string accessToken,
        CancellationToken cancellationToken = default);
}
