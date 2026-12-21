using System.Globalization;
using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using static BiblioFlow.Desktop.Services.SupabaseRecordMapping;

namespace BiblioFlow.Desktop.Dao;

/// <summary>
/// DAO pattern: reads and writes physical copies through Supabase PostgREST.
/// </summary>
public sealed class SupabaseCopyDao(SupabaseDataRestClient dataClient) : ICopyDao
{
    private const int RestPageSize = 1000;
    private const int SearchBookLimit = 100;
    private const string CopySelect =
        "id,book_id,inventory_code,location,status,created_at,updated_at,book:books(title,isbn)";

    private readonly SupabaseDataRestClient _dataClient =
        dataClient ?? throw new ArgumentNullException(nameof(dataClient));

    public async Task<List<BookCopy>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var copies = new List<BookCopy>();
        var page = 1;
        while (true)
        {
            var result = await _dataClient.GetPageAsync<CopyRow>(
                "copies",
                new Dictionary<string, string>
                {
                    ["select"] = CopySelect,
                    ["order"] = "inventory_code.asc,id.asc"
                },
                page,
                RestPageSize,
                cancellationToken);
            copies.AddRange(result.Items.Select(MapCopy));
            if (page >= PageCount(result.TotalCount))
                return copies;
            page++;
        }
    }

    public async Task<PagedResult<BookCopy>> GetPageAsync(CopyQuery query, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, string>
        {
            ["select"] = CopySelect,
            ["order"] = $"{GetCopySort(query.SortField, query.SortDescending)},id.asc"
        };
        if (query.Status.HasValue)
            parameters["status"] = $"eq.{ToDatabaseStatus(query.Status.Value)}";
        if (!string.IsNullOrWhiteSpace(query.Location))
            parameters["location"] = $"eq.\"{EscapeFilterText(query.Location.Trim())}\"";
        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            // PostgREST cannot reference embedded columns inside an "or" filter, so matching
            // books are resolved first and copies are then matched by code or by book.
            var pattern = ContainsPattern(query.SearchText);
            var matchingBooks = await _dataClient.GetRowsAsync<IdRow>(
                "books",
                new Dictionary<string, string>
                {
                    ["select"] = "id",
                    ["or"] = $"(title.ilike.{pattern},isbn.ilike.{pattern})",
                    ["limit"] = SearchBookLimit.ToString(CultureInfo.InvariantCulture)
                },
                cancellationToken);
            var bookIds = matchingBooks.Select(row => ParseId(row.Id, "book")).ToArray();
            if (bookIds.Length > 0)
                parameters["or"] = $"(inventory_code.ilike.{pattern},book_id.{InList(bookIds)})";
            else
                parameters["inventory_code"] = $"ilike.{pattern}";
        }

        var pageSize = Math.Clamp(query.PageSize, 1, RestPageSize);
        var pageResult = await _dataClient.GetPageAsync<CopyRow>(
            "copies",
            parameters,
            query.Page,
            pageSize,
            cancellationToken);

        return new PagedResult<BookCopy>
        {
            Items = pageResult.Items.Select(MapCopy).ToList(),
            TotalCount = pageResult.TotalCount,
            Page = pageResult.Page,
            PageSize = pageSize
        };
    }

    public async Task<BookCopy?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var result = await _dataClient.GetPageAsync<CopyRow>(
            "copies",
            new Dictionary<string, string>
            {
                ["select"] = CopySelect,
                ["id"] = $"eq.{id:D}"
            },
            1,
            1,
            cancellationToken);
        return result.Items.Count == 0 ? null : MapCopy(result.Items[0]);
    }

    public async Task<IReadOnlyList<string>> GetLocationsAsync(CancellationToken cancellationToken = default)
    {
        var locations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var page = 1;
        while (true)
        {
            var result = await _dataClient.GetPageAsync<LocationRow>(
                "copies",
                new Dictionary<string, string>
                {
                    ["select"] = "id,location",
                    ["order"] = "location.asc,id.asc"
                },
                page,
                RestPageSize,
                cancellationToken);
            foreach (var row in result.Items)
                locations.Add(RequireText(row.Location, "copy location"));

            if (page >= PageCount(result.TotalCount))
            {
                return locations
                    .OrderBy(location => location, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();
            }

            page++;
        }
    }

    public async Task<IReadOnlyList<BookCopy>> InsertAsync(BookCopy copy, CancellationToken cancellationToken = default)
    {
        var rows = await _dataClient.PostRowsAsync<CopyRow>(
            "copies",
            new CopyWritePayload(
                copy.BookId,
                copy.InventoryCode.Trim(),
                copy.Location.Trim(),
                ToDatabaseStatus(copy.Status)),
            new Dictionary<string, string> { ["select"] = CopySelect },
            cancellationToken);
        return rows.Select(MapCopy).ToArray();
    }

    public async Task<BookCopy> UpdateAsync(
        BookCopy copy,
        CopyStatus expectedStatus,
        CancellationToken cancellationToken = default)
    {
        // update_copy locks the book before the copy, like every circulation RPC.
        var row = await _dataClient.InvokeRpcAsync<CopyRow>(
            "update_copy",
            new UpdateCopyPayload(
                copy.Id,
                ToDatabaseStatus(expectedStatus),
                copy.BookId,
                copy.InventoryCode.Trim(),
                copy.Location.Trim(),
                ToDatabaseStatus(copy.Status)),
            new Dictionary<string, string> { ["select"] = CopySelect },
            cancellationToken);
        return MapCopy(row);
    }

    public async Task<int> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var rows = await _dataClient.DeleteRowsAsync<IdRow>(
            "copies",
            new Dictionary<string, string>
            {
                ["id"] = $"eq.{id:D}",
                ["select"] = "id"
            },
            cancellationToken);
        return rows.Count;
    }

    public async Task<IReadOnlySet<Guid>> GetCopyIdsWithLoansAsync(
        IReadOnlyList<Guid> copyIds,
        CancellationToken cancellationToken = default)
    {
        var filterValue = string.Join(",", copyIds.Select(id => id.ToString("D")));
        var hasLoans = new HashSet<Guid>();
        var page = 1;
        while (true)
        {
            var result = await _dataClient.GetPageAsync<LoanCopyRow>(
                "loans",
                new Dictionary<string, string>
                {
                    ["select"] = "copy_id",
                    ["copy_id"] = $"in.({filterValue})",
                    ["order"] = "id.asc"
                },
                page,
                RestPageSize,
                cancellationToken);
            foreach (var row in result.Items)
                hasLoans.Add(ParseId(row.CopyId, "loan copy"));

            if (page >= PageCount(result.TotalCount))
                return hasLoans;
            page++;
        }
    }

    private static BookCopy MapCopy(CopyRow row)
    {
        if (!Enum.TryParse<CopyStatus>(ToEnumStatus(RequireText(row.Status, "copy status")), true, out var status) ||
            !Enum.IsDefined(status))
        {
            throw InvalidData("Supabase returned an unsupported copy status.");
        }

        var book = row.Book ?? throw InvalidData("Supabase did not return the associated catalog book.");

        return new BookCopy
        {
            Id = ParseId(row.Id, "copy"),
            BookId = ParseId(row.BookId, "copy book"),
            InventoryCode = RequireText(row.InventoryCode, "inventory code"),
            Location = RequireText(row.Location, "copy location"),
            Status = status,
            HasLoanHistory = false,
            CreatedAt = row.CreatedAt.LocalDateTime,
            UpdatedAt = row.UpdatedAt.LocalDateTime,
            BookTitle = RequireText(book.Title, "book title"),
            BookIsbn = RequireText(book.Isbn, "ISBN")
        };
    }

    private static string GetCopySort(CopySortField field, bool descending)
    {
        var column = field switch
        {
            // The select embeds the book under the alias "book"; ordering must use that alias.
            CopySortField.BookTitle => "book(title)",
            CopySortField.Isbn => "book(isbn)",
            CopySortField.Location => "location",
            CopySortField.Status => "status",
            CopySortField.UpdatedAt => "updated_at",
            _ => "inventory_code"
        };
        return $"{column}.{(descending ? "desc" : "asc")}";
    }

    private static string ToDatabaseStatus(CopyStatus status) => status switch
    {
        CopyStatus.Available => "available",
        CopyStatus.OnLoan => "on_loan",
        CopyStatus.Reserved => "reserved",
        CopyStatus.UnderRepair => "under_repair",
        CopyStatus.Withdrawn => "withdrawn",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported copy status.")
    };

    private static string ToEnumStatus(string status) => status switch
    {
        "on_loan" => nameof(CopyStatus.OnLoan),
        "under_repair" => nameof(CopyStatus.UnderRepair),
        "available" => nameof(CopyStatus.Available),
        "reserved" => nameof(CopyStatus.Reserved),
        "withdrawn" => nameof(CopyStatus.Withdrawn),
        _ => status
    };

    private static int PageCount(int totalCount) =>
        totalCount == 0 ? 1 : (int)Math.Ceiling(totalCount / (double)RestPageSize);

    private sealed record CopyWritePayload(
        [property: JsonPropertyName("book_id")] Guid BookId,
        [property: JsonPropertyName("inventory_code")] string InventoryCode,
        [property: JsonPropertyName("location")] string Location,
        [property: JsonPropertyName("status")] string Status);

    private sealed record UpdateCopyPayload(
        [property: JsonPropertyName("p_copy_id")] Guid CopyId,
        [property: JsonPropertyName("p_expected_status")] string ExpectedStatus,
        [property: JsonPropertyName("p_book_id")] Guid BookId,
        [property: JsonPropertyName("p_inventory_code")] string InventoryCode,
        [property: JsonPropertyName("p_location")] string Location,
        [property: JsonPropertyName("p_status")] string Status);

    private sealed class CopyRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("book_id")]
        public string? BookId { get; init; }

        [JsonPropertyName("inventory_code")]
        public string? InventoryCode { get; init; }

        [JsonPropertyName("location")]
        public string? Location { get; init; }

        [JsonPropertyName("status")]
        public string? Status { get; init; }

        [JsonPropertyName("created_at")]
        public DateTimeOffset CreatedAt { get; init; }

        [JsonPropertyName("updated_at")]
        public DateTimeOffset UpdatedAt { get; init; }

        [JsonPropertyName("book")]
        public BookReference? Book { get; init; }
    }

    private sealed class BookReference
    {
        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("isbn")]
        public string? Isbn { get; init; }
    }

    private sealed class LocationRow
    {
        [JsonPropertyName("location")]
        public string? Location { get; init; }
    }

    private sealed class LoanCopyRow
    {
        [JsonPropertyName("copy_id")]
        public string? CopyId { get; init; }
    }
}
