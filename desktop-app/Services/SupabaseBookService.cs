using System.Net;
using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services;

public sealed class SupabaseBookService : IBookService
{
    private const int CopyCountBatchSize = 50;
    private const int RestPageSize = 1000;
    private const string BookSelect =
        "id,title,authors,isbn,publisher,publication_year,category_id,language,description,created_at,updated_at,category:categories(name)";
    private const string CopyCountSelect = "book_id,status";

    private readonly SupabaseDataRestClient _dataClient;
    private readonly IUserSessionService _userSessionService;

    public SupabaseBookService(
        SupabaseDataRestClient dataClient,
        IUserSessionService userSessionService)
    {
        _dataClient = dataClient ?? throw new ArgumentNullException(nameof(dataClient));
        _userSessionService = userSessionService
                              ?? throw new ArgumentNullException(nameof(userSessionService));
    }

    public async Task<IReadOnlyList<Category>> GetCategoriesAsync(
        CancellationToken cancellationToken = default)
    {
        var categories = new List<Category>();
        var page = 1;
        while (true)
        {
            var result = await _dataClient.GetPageAsync<CategoryRow>(
                "categories",
                new Dictionary<string, string>
                {
                    ["select"] = "id,name",
                    ["order"] = "name.asc,id.asc"
                },
                page,
                RestPageSize,
                cancellationToken);

            categories.AddRange(result.Items.Select(row => new Category
            {
                Id = ParseId(row.Id, "category"),
                Name = RequireText(row.Name, "category name")
            }));

            if (page >= PageCount(result.TotalCount, RestPageSize))
                return categories;

            page++;
        }
    }

    public async Task<PagedResult<Book>> GetBooksAsync(
        BookQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var filters = new Dictionary<string, string>
        {
            ["select"] = BookSelect,
            ["order"] = $"{GetBookSort(query.SortField, query.SortDescending)},id.asc"
        };
        if (query.CategoryId is { } categoryId && categoryId != Guid.Empty)
            filters["category_id"] = $"eq.{categoryId:D}";
        if (!string.IsNullOrWhiteSpace(query.SearchText))
            filters["or"] = BuildBookSearch(query.SearchText.Trim());

        var pageSize = Math.Clamp(query.PageSize, 1, RestPageSize);
        var pageResult = await _dataClient.GetPageAsync<BookRow>(
            "books",
            filters,
            query.Page,
            pageSize,
            cancellationToken);
        var books = pageResult.Items.Select(MapBook).ToArray();
        await ApplyCopyCountsAsync(books, cancellationToken);

        return new PagedResult<Book>
        {
            Items = books,
            TotalCount = pageResult.TotalCount,
            Page = pageResult.Page,
            PageSize = pageSize
        };
    }

    public async Task<Book?> GetBookByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
            return null;

        var result = await _dataClient.GetPageAsync<BookRow>(
            "books",
            new Dictionary<string, string>
            {
                ["select"] = BookSelect,
                ["id"] = $"eq.{id:D}"
            },
            1,
            1,
            cancellationToken);
        var book = result.Items.Count == 0 ? null : MapBook(result.Items[0]);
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

        var rows = await _dataClient.PostRowsAsync<BookRow>(
            "books",
            CreateWritePayload(book),
            new Dictionary<string, string> { ["select"] = BookSelect },
            cancellationToken);
        if (rows.Count != 1)
            throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                "Supabase did not return the created catalog record.");

        var created = MapBook(rows[0]);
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

        var rows = await _dataClient.PatchRowsAsync<BookRow>(
            "books",
            CreateWritePayload(book),
            new Dictionary<string, string>
            {
                ["id"] = $"eq.{book.Id:D}",
                ["select"] = BookSelect
            },
            cancellationToken);
        if (rows.Count == 0)
            throw new KeyNotFoundException("The selected book no longer exists or cannot be updated.");
        if (rows.Count != 1)
            throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                "Supabase returned an unexpected number of updated catalog records.");

        var updated = MapBook(rows[0]);
        await ApplyCopyCountsAsync([updated], cancellationToken);
        return updated;
    }

    public async Task DeleteBookAsync(Guid id, CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (id == Guid.Empty)
            throw new ArgumentException("A valid book ID is required.", nameof(id));

        var rows = await _dataClient.DeleteRowsAsync<IdRow>(
            "books",
            new Dictionary<string, string>
            {
                ["id"] = $"eq.{id:D}",
                ["select"] = "id"
            },
            cancellationToken);
        if (rows.Count == 0)
            throw new KeyNotFoundException("The selected book no longer exists or cannot be deleted.");
        if (rows.Count != 1)
            throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                "Supabase deleted an unexpected number of catalog records.");
    }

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
                var ids = bookBatch.Select(book => book.Id).ToArray();
                var counts = await ReadStaffCopyCountsAsync(ids, cancellationToken);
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
            var response = await _dataClient.PostRowsAsync<AvailabilityRow>(
                "rpc/get_books_availability",
                new AvailabilityRequest(idBatch),
                cancellationToken: cancellationToken);
            var availability = new Dictionary<Guid, int>();
            foreach (var row in response)
            {
                var id = ParseId(row.BookId, "book");
                if (!idBatch.Contains(id) ||
                    row.AvailableCopies < 0 ||
                    row.AvailableCopies > int.MaxValue ||
                    !availability.TryAdd(id, (int)row.AvailableCopies))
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

    private async Task<Dictionary<Guid, CopyCounts>> ReadStaffCopyCountsAsync(
        Guid[] bookIds,
        CancellationToken cancellationToken)
    {
        var counts = bookIds.ToDictionary(id => id, _ => new CopyCounts());
        var ids = string.Join(",", bookIds.Select(id => id.ToString("D")));
        var page = 1;
        while (true)
        {
            var result = await _dataClient.GetPageAsync<CopyCountRow>(
                "copies",
                new Dictionary<string, string>
                {
                    ["select"] = CopyCountSelect,
                    ["book_id"] = $"in.({ids})",
                    ["order"] = "id.asc"
                },
                page,
                RestPageSize,
                cancellationToken);
            foreach (var row in result.Items)
            {
                var bookId = ParseId(row.BookId, "copy book");
                if (!counts.TryGetValue(bookId, out var count))
                    throw new SupabaseDataException(
                        HttpStatusCode.OK,
                        null,
                        "Supabase returned copy data for an unrequested book.");
                checked
                {
                    count.Total++;
                    if (string.Equals(row.Status, "available", StringComparison.Ordinal))
                        count.Available++;
                }
            }

            if (page >= PageCount(result.TotalCount, RestPageSize))
                return counts;
            page++;
        }
    }

    private static Book MapBook(BookRow row) => new()
    {
        Id = ParseId(row.Id, "book"),
        Title = RequireText(row.Title, "book title"),
        Authors = RequireText(row.Authors, "book authors"),
        Isbn = RequireText(row.Isbn, "ISBN"),
        Publisher = row.Publisher,
        PublicationYear = row.PublicationYear,
        CategoryId = row.CategoryId,
        CategoryName = row.Category?.Name ?? "Uncategorized",
        Language = RequireText(row.Language, "book language"),
        Description = row.Description,
        CoverImageUrl = null,
        CreatedAt = row.CreatedAt.LocalDateTime,
        UpdatedAt = row.UpdatedAt.LocalDateTime,
        HasCompleteCopyCounts = false
    };

    private static BookWritePayload CreateWritePayload(Book book)
    {
        if (!string.IsNullOrWhiteSpace(book.CoverImageUrl))
        {
            throw new NotSupportedException(
                "The current Supabase books table does not support cover image URLs.");
        }

        return new BookWritePayload(
            book.Title.Trim(),
            book.Authors.Trim(),
            book.Isbn.Trim(),
            NormalizeOptional(book.Publisher),
            book.PublicationYear,
            book.CategoryId is { } categoryId && categoryId != Guid.Empty ? categoryId : null,
            string.IsNullOrWhiteSpace(book.Language) ? "es" : book.Language.Trim(),
            NormalizeOptional(book.Description));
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
    }

    private static string GetBookSort(BookSortField field, bool descending)
    {
        var column = field switch
        {
            BookSortField.Authors => "authors",
            BookSortField.Isbn => "isbn",
            // The select embeds the category under the alias "category"; ordering must use it.
            BookSortField.CategoryName => "category(name)",
            BookSortField.Publisher => "publisher",
            BookSortField.PublicationYear => "publication_year",
            _ => "title"
        };
        var direction = descending ? "desc" : "asc";
        var nulls = field is BookSortField.CategoryName or BookSortField.PublicationYear
            ? ".nullslast"
            : string.Empty;
        return $"{column}.{direction}{nulls}";
    }

    private static string BuildBookSearch(string term)
    {
        var escaped = term
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal)
            .Replace("*", "\\*", StringComparison.Ordinal);
        var pattern = $"\"*{escaped}*\"";
        return $"(title.ilike.{pattern},authors.ilike.{pattern},isbn.ilike.{pattern})";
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

    private static int PageCount(int totalCount, int pageSize) =>
        totalCount == 0 ? 1 : (int)Math.Ceiling(totalCount / (double)pageSize);

    private static Guid ParseId(string? value, string recordName)
    {
        if (Guid.TryParse(value, out var id) && id != Guid.Empty)
            return id;
        throw new SupabaseDataException(
            HttpStatusCode.OK,
            null,
            $"Supabase returned an invalid {recordName} ID.");
    }

    private static string RequireText(string? value, string fieldName) =>
        !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                $"Supabase returned an invalid {fieldName}.");

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed class CopyCounts
    {
        public int Total { get; set; }
        public int Available { get; set; }
    }

    private sealed record BookWritePayload(
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("authors")] string Authors,
        [property: JsonPropertyName("isbn")] string Isbn,
        [property: JsonPropertyName("publisher")] string? Publisher,
        [property: JsonPropertyName("publication_year")] int? PublicationYear,
        [property: JsonPropertyName("category_id")] Guid? CategoryId,
        [property: JsonPropertyName("language")] string Language,
        [property: JsonPropertyName("description")] string? Description);

    private sealed record AvailabilityRequest(
        [property: JsonPropertyName("p_book_ids")] Guid[] BookIds);

    private sealed class BookRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("authors")]
        public string? Authors { get; init; }

        [JsonPropertyName("isbn")]
        public string? Isbn { get; init; }

        [JsonPropertyName("publisher")]
        public string? Publisher { get; init; }

        [JsonPropertyName("publication_year")]
        public int? PublicationYear { get; init; }

        [JsonPropertyName("category_id")]
        public Guid? CategoryId { get; init; }

        [JsonPropertyName("language")]
        public string? Language { get; init; }

        [JsonPropertyName("description")]
        public string? Description { get; init; }

        [JsonPropertyName("created_at")]
        public DateTimeOffset CreatedAt { get; init; }

        [JsonPropertyName("updated_at")]
        public DateTimeOffset UpdatedAt { get; init; }

        [JsonPropertyName("category")]
        public CategoryRow? Category { get; init; }
    }

    private sealed class CategoryRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("name")]
        public string? Name { get; init; }
    }

    private sealed class CopyCountRow
    {
        [JsonPropertyName("book_id")]
        public string? BookId { get; init; }

        [JsonPropertyName("status")]
        public string? Status { get; init; }
    }

    private sealed class AvailabilityRow
    {
        [JsonPropertyName("book_id")]
        public string? BookId { get; init; }

        [JsonPropertyName("available_copies")]
        public long AvailableCopies { get; init; }
    }

    private sealed class IdRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }
    }
}
