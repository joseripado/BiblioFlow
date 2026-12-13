namespace BiblioFlow.Desktop.Services.Interfaces;

/// <summary>Provides the live number of overdue loans for the sidebar badge.</summary>
public interface IOverdueLoanCountService
{
    Task<int> GetOverdueLoanCountAsync(CancellationToken cancellationToken = default);
}
