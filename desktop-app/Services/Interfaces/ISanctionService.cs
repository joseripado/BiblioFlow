using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface ISanctionService
{
    Task<PagedResult<SanctionListItem>> GetSanctionsAsync(
        SanctionQuery query,
        CancellationToken cancellationToken = default);
    Task<SanctionListItem?> GetSanctionByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);
}
