using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IDashboardService
{
    Task<DashboardData> GetDashboardDataAsync(CancellationToken cancellationToken = default);
}
