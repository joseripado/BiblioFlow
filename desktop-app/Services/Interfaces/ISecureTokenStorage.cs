using BiblioFlow.Desktop.Services.Authentication;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface ISecureTokenStorage
{
    Task<StoredSupabaseSession?> ReadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(StoredSupabaseSession session, CancellationToken cancellationToken = default);
    Task ClearAsync(CancellationToken cancellationToken = default);
}
