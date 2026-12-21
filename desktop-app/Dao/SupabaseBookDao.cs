using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using static BiblioFlow.Desktop.Services.SupabaseRecordMapping;

namespace BiblioFlow.Desktop.Dao;

/// <summary>
/// DAO pattern: reads and writes catalog books through Supabase PostgREST.
/// </summary>
public sealed class SupabaseBookDao(SupabaseDataRestClient dataClient) : IBookDao
{
    private const int RestPageSize = 1000;
    private const string BookSelect =
        "id,title,authors,isbn,publisher,publication_year,category_id,language,description,created_at,updated_at,category:categories(name)";
    private const string CopyCountSelect = "book_id,status";

    private readonly SupabaseDataRestClient _dataClient =
        dataClient ?? throw new ArgumentNullException(nameof(dataClient));

    public async Task<IReadOnlyList<Category>> GetCategoriesAsync(CancellationToken cancellationToken = default)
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

            if (page >= PageCount(result.TotalCount))
                return categories;

            page++;
        }
    }

    public async Task<PagedResult<Book>> GetPageAsync(BookQuery query, CancellationToken cancellationToken = default)
    {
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

        return new PagedResult<Book>
        {
            Items = pageResult.Items.Select(MapBook).ToArray(),
            TotalCount = pageResult.TotalCount,
            Page = pageResult.Page,
            PageSize = pageSize
        };
    }

    public async Task<Book?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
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
        return result.Items.Count == 0 ? null : MapBook(result.Items[0]);
    }

    public async Task<IReadOnlyList<Book>> InsertAsync(Book book, CancellationToken cancellationToken = default)
    {
        var rows = await _dataClient.PostRowsAsync<BookRow>(
            "books",
            CreateWritePayload(book),
            new Dictionary<string, string> { ["select"] = BookSelect },
            cancellationToken);
        return rows.Select(MapBook).ToArray();
    }

    public async Task<IReadOnlyList<Book>> UpdateAsync(Book book, CancellationToken cancellationToken = default)
    {
        var rows = await _dataClient.PatchRowsAsync<BookRow>(
            "books",
            CreateWritePayload(book),
            new Dictionary<string, string>
            {
                ["id"] = $"eq.{book.Id:D}",
                ["select"] = BookSelect
            },
            cancellationToken);
        return rows.Select(MapBook).ToArray();
    }

    public async Task<int> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var rows = await _dataClient.DeleteRowsAsync<IdRow>(
            "books",
            new Dictionary<string, string>
            {
                ["id"] = $"eq.{id:D}",
                ["select"] = "id"
            },
            cancellationToken);
        return rows.Count;
    }

    public async Task<IReadOnlyDictionary<Guid, (int Total, int Available)>> GetCopyCountsAsync(
        IReadOnlyList<Guid> bookIds,
        CancellationToken cancellationToken = default)
    {
        var counts = bookIds.ToDictionary(id => id, _ => (Total: 0, Available: 0));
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
                    throw InvalidData("Supabase returned copy data for an unrequested book.");
                checked
                {
                    count.Total++;
                    if (string.Equals(row.Status, "available", StringComparison.Ordinal))
                        count.Available++;
                }

                counts[bookId] = count;
            }

            if (page >= PageCount(result.TotalCount))
                return counts;
            page++;
        }
    }

    public async Task<IReadOnlyList<(Guid BookId, long AvailableCopies)>> GetPublicAvailabilityAsync(
        IReadOnlyList<Guid> bookIds,
        CancellationToken cancellationToken = default)
    {
        var response = await _dataClient.PostRowsAsync<AvailabilityRow>(
            "rpc/get_books_availability",
            new AvailabilityRequest(bookIds.ToArray()),
            cancellationToken: cancellationToken);
        return response.Select(row => (ParseId(row.BookId, "book"), row.AvailableCopies)).ToArray();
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

    private static BookWritePayload CreateWritePayload(Book book) =>
        new(
            book.Title.Trim(),
            book.Authors.Trim(),
            book.Isbn.Trim(),
            NormalizeOptional(book.Publisher),
            book.PublicationYear,
            book.CategoryId is { } categoryId && categoryId != Guid.Empty ? categoryId : null,
            string.IsNullOrWhiteSpace(book.Language) ? "es" : book.Language.Trim(),
            NormalizeOptional(book.Description));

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
        var pattern = ContainsPattern(term);
        return $"(title.ilike.{pattern},authors.ilike.{pattern},isbn.ilike.{pattern})";
    }

    private static int PageCount(int totalCount) =>
        totalCount == 0 ? 1 : (int)Math.Ceiling(totalCount / (double)RestPageSize);

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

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
}
