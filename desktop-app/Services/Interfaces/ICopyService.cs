using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface ICopyService
{
    event Action? CopiesChanged;
    Task<IReadOnlyList<BookCopy>> GetCopiesAsync(CancellationToken cancellationToken = default);
    Task<PagedResult<BookCopy>> GetCopiesAsync(CopyQuery query, CancellationToken cancellationToken = default);
    Task<BookCopy?> GetCopyByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetLocationsAsync(CancellationToken cancellationToken = default);
    Task<BookCopy> CreateCopyAsync(BookCopy copy, CancellationToken cancellationToken = default);
    Task<BookCopy> UpdateCopyAsync(BookCopy copy, CancellationToken cancellationToken = default);
    Task<BookCopy> ReserveCopyAsync(Guid id, CancellationToken cancellationToken = default);
    Task<BookCopy> ReleaseReservedCopyAsync(Guid id, CancellationToken cancellationToken = default);
    Task DeleteCopyAsync(Guid id, CancellationToken cancellationToken = default);
}
