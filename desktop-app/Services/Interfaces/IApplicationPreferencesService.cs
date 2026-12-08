using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IApplicationPreferencesService
{
    Task<ApplicationPreferences> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(ApplicationPreferences preferences, CancellationToken cancellationToken = default);
}
