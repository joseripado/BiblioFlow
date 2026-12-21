using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Dao;

/// <summary>
/// DAO pattern: data access for catalog books (tables books and categories).
/// It only runs queries and maps rows; permissions, validation and error messages
/// stay in SupabaseBookService.
/// </summary>
public interface IBookDao
{
    Task<IReadOnlyList<Category>> GetCategoriesAsync(CancellationToken cancellationToken = default);

    Task<PagedResult<Book>> GetPageAsync(BookQuery query, CancellationToken cancellationToken = default);

    Task<Book?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Inserts the book and returns the rows Supabase sent back.</summary>
    Task<IReadOnlyList<Book>> InsertAsync(Book book, CancellationToken cancellationToken = default);

    /// <summary>Updates the book and returns the rows Supabase sent back (none if it no longer exists).</summary>
    Task<IReadOnlyList<Book>> UpdateAsync(Book book, CancellationToken cancellationToken = default);

    /// <summary>Deletes the book and returns how many rows were deleted.</summary>
    Task<int> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Total and available copies per book, read from the copies table (staff only by RLS).</summary>
    Task<IReadOnlyDictionary<Guid, (int Total, int Available)>> GetCopyCountsAsync(
        IReadOnlyList<Guid> bookIds,
        CancellationToken cancellationToken = default);

    /// <summary>Available copies per book through the public get_books_availability RPC.</summary>
    Task<IReadOnlyList<(Guid BookId, long AvailableCopies)>> GetPublicAvailabilityAsync(
        IReadOnlyList<Guid> bookIds,
        CancellationToken cancellationToken = default);
}
