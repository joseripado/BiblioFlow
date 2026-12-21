using System.Net;
using BiblioFlow.Desktop.Dao;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services;

/// <summary>
/// Catalog rules (permissions, validation, error messages) on top of <see cref="IBookDao"/>,
/// which does the actual Supabase data access.
/// </summary>
public sealed class SupabaseBookService : IBookService
{
    private const int CopyCountBatchSize = 50;

    private readonly IBookDao _bookDao;
    private readonly IUserSessionService _userSessionService;

    public SupabaseBookService(
        SupabaseDataRestClient dataClient,
        IUserSessionService userSessionService)
        : this(new DaoFactory(dataClient).CreateBookDao(), userSessionService)
    {
    }

    public SupabaseBookService(
        IBookDao bookDao,
        IUserSessionService userSessionService)
    {
        _bookDao = bookDao ?? throw new ArgumentNullException(nameof(bookDao));
        _userSessionService = userSessionService
                              ?? throw new ArgumentNullException(nameof(userSessionService));
    }

    public async Task<IReadOnlyList<Category>> GetCategoriesAsync(
        CancellationToken cancellationToken = default) =>
        await _bookDao.GetCategoriesAsync(cancellationToken);

    public async Task<PagedResult<Book>> GetBooksAsync(
        BookQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var page = await _bookDao.GetPageAsync(query, cancellationToken);
        await ApplyCopyCountsAsync(page.Items, cancellationToken);
        return page;
    }

    public async Task<Book?> GetBookByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
            return null;

        var book = await _bookDao.GetByIdAsync(id, cancellationToken);
        if (book is not null)
            await ApplyCopyCountsAsync([book], cancellationToken);
        return book;
    }

    public async Task<Book> CreateBookAsync(
        Book book,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(book);
        EnsureStaff();
        ValidateBook(book);

        var rows = await _bookDao.InsertAsync(book, cancellationToken);
        if (rows.Count != 1)
            throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                "Supabase did not return the created catalog record.");

        var created = rows[0];
        await ApplyCopyCountsAsync([created], cancellationToken);
        return created;
    }

    public async Task<Book> UpdateBookAsync(
        Book book,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(book);
        EnsureStaff();
        if (book.Id == Guid.Empty)
            throw new ArgumentException("A valid book ID is required.", nameof(book));
        ValidateBook(book);

        var rows = await _bookDao.UpdateAsync(book, cancellationToken);
        if (rows.Count == 0)
            throw new KeyNotFoundException("The selected book no longer exists or cannot be updated.");
        if (rows.Count != 1)
            throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                "Supabase returned an unexpected number of updated catalog records.");

        var updated = rows[0];
        await ApplyCopyCountsAsync([updated], cancellationToken);
        return updated;
    }

    public async Task DeleteBookAsync(Guid id, CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (id == Guid.Empty)
            throw new ArgumentException("A valid book ID is required.", nameof(id));

        var deleted = await _bookDao.DeleteAsync(id, cancellationToken);
        if (deleted == 0)
            throw new KeyNotFoundException("The selected book no longer exists or cannot be deleted.");
        if (deleted != 1)
            throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                "Supabase deleted an unexpected number of catalog records.");
    }

    // Staff see total and available copies; everyone else only sees the public availability.
    private async Task ApplyCopyCountsAsync(
        IReadOnlyList<Book> books,
        CancellationToken cancellationToken)
    {
        if (books.Count == 0)
            return;

        if (IsStaff())
        {
            foreach (var bookBatch in books.Chunk(CopyCountBatchSize))
            {
                var counts = await _bookDao.GetCopyCountsAsync(
                    bookBatch.Select(book => book.Id).ToArray(),
                    cancellationToken);
                foreach (var book in bookBatch)
                {
                    if (!counts.TryGetValue(book.Id, out var count))
                        throw new SupabaseDataException(
                            HttpStatusCode.OK,
                            null,
                            "Supabase did not return copy counts for every requested catalog book.");
                    book.TotalCopies = count.Total;
                    book.AvailableCopies = count.Available;
                    book.HasCompleteCopyCounts = true;
                }
            }

            return;
        }

        foreach (var idBatch in books.Select(book => book.Id).Chunk(CopyCountBatchSize))
        {
            var rows = await _bookDao.GetPublicAvailabilityAsync(idBatch, cancellationToken);
            var availability = new Dictionary<Guid, int>();
            foreach (var (id, availableCopies) in rows)
            {
                if (!idBatch.Contains(id) ||
                    availableCopies < 0 ||
                    availableCopies > int.MaxValue ||
                    !availability.TryAdd(id, (int)availableCopies))
                {
                    throw new SupabaseDataException(
                        HttpStatusCode.OK,
                        null,
                        "Supabase returned invalid catalog availability data.");
                }
            }

            foreach (var book in books.Where(book => idBatch.Contains(book.Id)))
            {
                if (!availability.TryGetValue(book.Id, out var availableCount))
                {
                    throw new SupabaseDataException(
                        HttpStatusCode.OK,
                        null,
                        "Supabase did not return availability for every requested catalog book.");
                }

                book.AvailableCopies = availableCount;
                book.TotalCopies = 0;
                book.HasCompleteCopyCounts = false;
            }
        }
    }

    private static void ValidateBook(Book book)
    {
        if (string.IsNullOrWhiteSpace(book.Title))
            throw new ArgumentException("The book title is required.");
        if (string.IsNullOrWhiteSpace(book.Authors))
            throw new ArgumentException("The author or authors field is required.");
        if (string.IsNullOrWhiteSpace(book.Isbn))
            throw new ArgumentException("The ISBN is required.");
        if (book.PublicationYear is < 0 or > 9999)
            throw new ArgumentException("The publication year must be between 0 and 9999.");
        if (!string.IsNullOrWhiteSpace(book.CoverImageUrl))
            throw new NotSupportedException(
                "The current Supabase books table does not support cover image URLs.");
    }

    private bool IsStaff() =>
        _userSessionService.GetCurrentOperator().RoleLabel is "Librarian" or "Admin";

    private void EnsureStaff()
    {
        if (!IsStaff())
        {
            throw new UnauthorizedAccessException(
                "Only librarians and administrators can modify the catalog.");
        }
    }
}
