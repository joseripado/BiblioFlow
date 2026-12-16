using System.Net;
using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services;

public sealed class SupabaseCopyService : ICopyService
{
    private const int RestPageSize = 1000;
    private const int FilterBatchSize = 50;
    private const int SearchBookLimit = 100;
    private const string CopySelect =
        "id,book_id,inventory_code,location,status,created_at,updated_at,book:books(title,isbn)";

    private const string CirculationManagedStatusMessage =
        "On-loan and reserved statuses are managed by loans and reservations.";
    private const string ChangedWhileEditingMessage =
        "The copy changed while it was being edited. Reload it and try again.";

    private static readonly IReadOnlyDictionary<string, Func<Exception>> UpdateErrors =
        new Dictionary<string, Func<Exception>>(StringComparer.Ordinal)
        {
            ["Copy not found"] = () => new KeyNotFoundException("The selected copy no longer exists."),
            ["Book not found"] = () => new KeyNotFoundException("The selected catalog book no longer exists."),
            ["Copy changed while it was being edited"] = () =>
                new InvalidOperationException(ChangedWhileEditingMessage),
            ["Loan and reservation copy statuses are managed by circulation"] = () =>
                new InvalidOperationException(CirculationManagedStatusMessage),
            ["Copies on loan or reserved cannot change book"] = () =>
                new InvalidOperationException("Copies that are on loan or reserved cannot be moved to another book."),
            ["Copies with reservation history cannot change book"] = () =>
                new InvalidOperationException("Copies with reservation history cannot be moved to another book."),
            ["Inventory code is required"] = () => new ArgumentException("The inventory code is required."),
            ["Copy location is required"] = () => new ArgumentException("The physical location is required.")
        };

    private readonly SupabaseDataRestClient _dataClient;
    private readonly IUserSessionService _userSessionService;

    public SupabaseCopyService(
        SupabaseDataRestClient dataClient,
        IUserSessionService userSessionService)
    {
        _dataClient = dataClient ?? throw new ArgumentNullException(nameof(dataClient));
        _userSessionService = userSessionService
                              ?? throw new ArgumentNullException(nameof(userSessionService));
    }

    public event Action? CopiesChanged;

    public async Task<IReadOnlyList<BookCopy>> GetCopiesAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        var copies = new List<BookCopy>();
        var page = 1;
        int totalCount;
        do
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
            totalCount = result.TotalCount;
            copies.AddRange(result.Items.Select(row => MapCopy(row, hasLoanHistory: false)));
            if (page >= PageCount(totalCount, RestPageSize))
                break;
            page++;
        } while (true);

        await ApplyLoanHistoryAsync(copies, cancellationToken);
        return copies;
    }

    public async Task<PagedResult<BookCopy>> GetCopiesAsync(
        CopyQuery query,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        ArgumentNullException.ThrowIfNull(query);

        var parameters = new Dictionary<string, string>
        {
            ["select"] = CopySelect,
            ["order"] = $"{GetCopySort(query.SortField, query.SortDescending)},id.asc"
        };
        if (query.Status.HasValue)
            parameters["status"] = $"eq.{ToDatabaseStatus(query.Status.Value)}";
        if (!string.IsNullOrWhiteSpace(query.Location))
            parameters["location"] = $"eq.{QuoteFilterValue(query.Location.Trim())}";
        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            // PostgREST cannot reference embedded columns inside an "or" filter, so matching
            // books are resolved first and copies are then matched by code or by book.
            var pattern = SupabaseRecordMapping.ContainsPattern(query.SearchText);
            var matchingBooks = await _dataClient.GetRowsAsync<IdRow>(
                "books",
                new Dictionary<string, string>
                {
                    ["select"] = "id",
                    ["or"] = $"(title.ilike.{pattern},isbn.ilike.{pattern})",
                    ["limit"] = SearchBookLimit.ToString(System.Globalization.CultureInfo.InvariantCulture)
                },
                cancellationToken);
            var bookIds = matchingBooks.Select(row => ParseId(row.Id, "book")).ToArray();
            if (bookIds.Length > 0)
                parameters["or"] = $"(inventory_code.ilike.{pattern},book_id.{SupabaseRecordMapping.InList(bookIds)})";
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
        var copies = pageResult.Items.Select(row => MapCopy(row, hasLoanHistory: false)).ToList();
        await ApplyLoanHistoryAsync(copies, cancellationToken);

        return new PagedResult<BookCopy>
        {
            Items = copies,
            TotalCount = pageResult.TotalCount,
            Page = pageResult.Page,
            PageSize = pageSize
        };
    }

    public async Task<BookCopy?> GetCopyByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (id == Guid.Empty)
            return null;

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
        if (result.Items.Count == 0)
            return null;

        var copy = MapCopy(result.Items[0], hasLoanHistory: false);
        await ApplyLoanHistoryAsync([copy], cancellationToken);
        return copy;
    }

    public async Task<IReadOnlyList<string>> GetLocationsAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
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

            if (page >= PageCount(result.TotalCount, RestPageSize))
            {
                return locations
                    .OrderBy(location => location, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();
            }

            page++;
        }
    }

    public async Task<BookCopy> CreateCopyAsync(
        BookCopy copy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(copy);
        EnsureStaff();
        ValidateCopy(copy);
        if (copy.Status is CopyStatus.OnLoan or CopyStatus.Reserved)
            throw new InvalidOperationException(CirculationManagedStatusMessage);

        var rows = await _dataClient.PostRowsAsync<CopyRow>(
            "copies",
            CreateWritePayload(copy),
            new Dictionary<string, string> { ["select"] = CopySelect },
            cancellationToken);
        if (rows.Count != 1)
            throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                "Supabase did not return the created physical copy.");

        var created = MapCopy(rows[0], hasLoanHistory: false);
        CopiesChanged?.Invoke();
        return created;
    }

    public async Task<BookCopy> UpdateCopyAsync(
        BookCopy copy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(copy);
        EnsureStaff();
        if (copy.Id == Guid.Empty)
            throw new ArgumentException("A valid copy ID is required.", nameof(copy));
        ValidateCopy(copy);

        var existing = await GetCopyByIdAsync(copy.Id, cancellationToken)
                       ?? throw new KeyNotFoundException("The selected copy no longer exists.");
        EnsureManualStatusTransitionAllowed(existing.Status, copy.Status);

        // update_copy locks the book before the copy, like every circulation RPC, and only
        // applies the change if the copy still has the status this edit started from.
        CopyRow row;
        try
        {
            row = await _dataClient.InvokeRpcAsync<CopyRow>(
                "update_copy",
                new UpdateCopyPayload(
                    copy.Id,
                    ToDatabaseStatus(existing.Status),
                    copy.BookId,
                    copy.InventoryCode.Trim(),
                    copy.Location.Trim(),
                    ToDatabaseStatus(copy.Status)),
                new Dictionary<string, string> { ["select"] = CopySelect },
                cancellationToken);
        }
        catch (SupabaseDataException exception)
        {
            throw SupabaseRecordMapping.MapRpcError(
                exception,
                "Only librarians and administrators can update physical copies.",
                UpdateErrors);
        }

        var updated = MapCopy(row, existing.HasLoanHistory);
        CopiesChanged?.Invoke();
        return updated;
    }

    // In Supabase, copies are reserved and released only by the reservation RPCs
    // (create_reservation, cancel_reservation, pickup_reservation, daily maintenance).
    public Task<BookCopy> ReserveCopyAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        return Task.FromException<BookCopy>(new InvalidOperationException(CirculationManagedStatusMessage));
    }

    public Task<BookCopy> ReleaseReservedCopyAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        return Task.FromException<BookCopy>(new InvalidOperationException(CirculationManagedStatusMessage));
    }

    public async Task DeleteCopyAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        var existing = await GetCopyByIdAsync(id, cancellationToken)
                       ?? throw new KeyNotFoundException("The selected copy no longer exists.");
        if (existing.Status is CopyStatus.OnLoan or CopyStatus.Reserved || existing.HasLoanHistory)
        {
            throw new InvalidOperationException(
                "This copy cannot be deleted while it is on loan, reserved, or has loan history.");
        }

        var rows = await _dataClient.DeleteRowsAsync<IdRow>(
            "copies",
            new Dictionary<string, string>
            {
                ["id"] = $"eq.{id:D}",
                ["select"] = "id"
            },
            cancellationToken);
        if (rows.Count == 0)
            throw new KeyNotFoundException("The selected copy no longer exists or cannot be deleted.");
        if (rows.Count != 1)
            throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                "Supabase deleted an unexpected number of physical copies.");

        CopiesChanged?.Invoke();
    }

    private async Task ApplyLoanHistoryAsync(
        IReadOnlyList<BookCopy> copies,
        CancellationToken cancellationToken)
    {
        foreach (var copyBatch in copies.Chunk(FilterBatchSize))
        {
            var copyIds = copyBatch.Select(copy => copy.Id).ToArray();
            var filterValue = string.Join(",", copyIds.Select(id => id.ToString("D")));
            var page = 1;
            var hasLoans = new HashSet<Guid>();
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
                {
                    hasLoans.Add(ParseId(row.CopyId, "loan copy"));
                }

                if (page >= PageCount(result.TotalCount, RestPageSize))
                    break;
                page++;
            }

            foreach (var copy in copyBatch)
                copy.HasLoanHistory = hasLoans.Contains(copy.Id);
        }
    }

    private static CopyWritePayload CreateWritePayload(BookCopy copy) =>
        new(
            copy.BookId,
            copy.InventoryCode.Trim(),
            copy.Location.Trim(),
            ToDatabaseStatus(copy.Status));

    private static void ValidateCopy(BookCopy copy)
    {
        if (copy.BookId == Guid.Empty)
            throw new ArgumentException("A valid associated book is required.");
        if (string.IsNullOrWhiteSpace(copy.InventoryCode))
            throw new ArgumentException("The inventory code is required.");
        if (string.IsNullOrWhiteSpace(copy.Location))
            throw new ArgumentException("The physical location is required.");
        if (!Enum.IsDefined(copy.Status))
            throw new ArgumentException("The selected copy status is not supported.");
    }

    private static void EnsureManualStatusTransitionAllowed(
        CopyStatus currentStatus,
        CopyStatus nextStatus)
    {
        if (currentStatus != nextStatus &&
            (currentStatus is CopyStatus.OnLoan or CopyStatus.Reserved ||
             nextStatus is CopyStatus.OnLoan or CopyStatus.Reserved))
        {
            throw new InvalidOperationException(CirculationManagedStatusMessage);
        }
    }

    private void EnsureStaff()
    {
        if (_userSessionService.GetCurrentOperator().RoleLabel is not ("Librarian" or "Admin"))
        {
            throw new UnauthorizedAccessException(
                "Only librarians and administrators can access physical copy records.");
        }
    }

    private static BookCopy MapCopy(CopyRow row, bool hasLoanHistory)
    {
        if (!Enum.TryParse<CopyStatus>(ToEnumStatus(RequireText(row.Status, "copy status")), true, out var status) ||
            !Enum.IsDefined(status))
        {
            throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                "Supabase returned an unsupported copy status.");
        }

        var book = row.Book
                   ?? throw new SupabaseDataException(
                       HttpStatusCode.OK,
                       null,
                       "Supabase did not return the associated catalog book.");
        return new BookCopy
        {
            Id = ParseId(row.Id, "copy"),
            BookId = ParseId(row.BookId, "copy book"),
            InventoryCode = RequireText(row.InventoryCode, "inventory code"),
            Location = RequireText(row.Location, "copy location"),
            Status = status,
            HasLoanHistory = hasLoanHistory,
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

    private static string QuoteFilterValue(string value) =>
        $"\"{EscapeFilterText(value)}\"";

    private static string EscapeFilterText(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal)
            .Replace("*", "\\*", StringComparison.Ordinal);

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

    private sealed class IdRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }
    }
}
