using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IReportService
{
    Task<ReportResult> GetReportAsync(
        ReportQuery query,
        CancellationToken cancellationToken = default);
}
