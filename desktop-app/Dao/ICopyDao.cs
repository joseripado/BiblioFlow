using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Dao;

/// <summary>
/// DAO pattern: data access for physical copies (table copies and the update_copy RPC).
/// It only runs queries and maps rows; permissions, validation and error messages
/// stay in SupabaseCopyService.
/// </summary>
public interface ICopyDao
{
    Task<List<BookCopy>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<PagedResult<BookCopy>> GetPageAsync(CopyQuery query, CancellationToken cancellationToken = default);

    Task<BookCopy?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Distinct copy locations, sorted alphabetically.</summary>
    Task<IReadOnlyList<string>> GetLocationsAsync(CancellationToken cancellationToken = default);

    /// <summary>Inserts the copy and returns the rows Supabase sent back.</summary>
    Task<IReadOnlyList<BookCopy>> InsertAsync(BookCopy copy, CancellationToken cancellationToken = default);

    /// <summary>
    /// Calls the update_copy RPC, which only applies the change if the copy still has
    /// <paramref name="expectedStatus"/>.
    /// </summary>
    Task<BookCopy> UpdateAsync(BookCopy copy, CopyStatus expectedStatus, CancellationToken cancellationToken = default);

    /// <summary>Deletes the copy and returns how many rows were deleted.</summary>
    Task<int> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>The subset of <paramref name="copyIds"/> that appear in at least one loan.</summary>
    Task<IReadOnlySet<Guid>> GetCopyIdsWithLoansAsync(
        IReadOnlyList<Guid> copyIds,
        CancellationToken cancellationToken = default);
}
