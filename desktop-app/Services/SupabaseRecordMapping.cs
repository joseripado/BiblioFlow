using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services;

/// <summary>
/// Row shapes and mapping helpers shared by the Supabase-backed services.
/// </summary>
internal static class SupabaseRecordMapping
{
    public const string ProfileColumns = "id,full_name,email,role,status,created_at";
    public const string CopyColumns = "id,book_id,inventory_code,location,status,created_at,updated_at";

    public static MemberProfile MapProfile(ProfileRow? row)
    {
        if (row is null)
            throw InvalidData("Supabase did not return the related member profile.");

        return new MemberProfile
        {
            Id = ParseId(row.Id, "profile"),
            FullName = RequireText(row.FullName, "profile name"),
            Email = string.IsNullOrWhiteSpace(row.Email) ? null : row.Email,
            Role = row.Role switch
            {
                "member" => ProfileRole.Member,
                "librarian" => ProfileRole.Librarian,
                "admin" => ProfileRole.Admin,
                _ => throw InvalidData("Supabase returned an unsupported profile role.")
            },
            Status = row.Status switch
            {
                "active" => ProfileStatus.Active,
                "sanctioned" => ProfileStatus.Sanctioned,
                "deregistered" => ProfileStatus.Deregistered,
                _ => throw InvalidData("Supabase returned an unsupported profile status.")
            },
            CreatedAt = row.CreatedAt.LocalDateTime
        };
    }

    public static BookCopy MapCopy(CopyRow? row, BookRow? book)
    {
        if (row is null)
            throw InvalidData("Supabase did not return the related physical copy.");
        book ??= row.Book ?? throw InvalidData("Supabase did not return the associated catalog book.");

        return new BookCopy
        {
            Id = ParseId(row.Id, "copy"),
            BookId = ParseId(row.BookId, "copy book"),
            InventoryCode = RequireText(row.InventoryCode, "inventory code"),
            Location = RequireText(row.Location, "copy location"),
            Status = row.Status switch
            {
                "available" => CopyStatus.Available,
                "on_loan" => CopyStatus.OnLoan,
                "reserved" => CopyStatus.Reserved,
                "under_repair" => CopyStatus.UnderRepair,
                "withdrawn" => CopyStatus.Withdrawn,
                _ => throw InvalidData("Supabase returned an unsupported copy status.")
            },
            HasLoanHistory = false,
            CreatedAt = row.CreatedAt.LocalDateTime,
            UpdatedAt = row.UpdatedAt.LocalDateTime,
            BookTitle = RequireText(book.Title, "book title"),
            BookIsbn = RequireText(book.Isbn, "ISBN")
        };
    }

    public static Book MapBook(BookRow? row)
    {
        if (row is null)
            throw InvalidData("Supabase did not return the related catalog book.");

        return new Book
        {
            Id = ParseId(row.Id, "book"),
            Title = RequireText(row.Title, "book title"),
            Isbn = RequireText(row.Isbn, "ISBN"),
            Authors = row.Authors ?? string.Empty
        };
    }

    public static string FormatTimestamp(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static string QuoteFilterValue(string value) => $"\"{value}\"";

    public static string EscapeFilterText(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal)
            .Replace("*", "\\*", StringComparison.Ordinal);

    public static string ContainsPattern(string term) =>
        QuoteFilterValue($"*{EscapeFilterText(term.Trim())}*");

    public static string InList(IEnumerable<Guid> ids) =>
        $"in.({string.Join(",", ids.Select(id => id.ToString("D")))})";

    public static Guid ParseId(string? value, string recordName) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty
            ? id
            : throw InvalidData($"Supabase returned an invalid {recordName} ID.");

    public static string RequireText(string? value, string fieldName) =>
        !string.IsNullOrWhiteSpace(value)
            ? value
            : throw InvalidData($"Supabase returned an invalid {fieldName}.");

    public static SupabaseDataException InvalidData(string message) =>
        new(HttpStatusCode.OK, null, message);

    /// <summary>
    /// Translates an RPC failure into a user-facing exception. Only known database messages
    /// are translated; everything else keeps the generic, sanitized SupabaseDataException.
    /// </summary>
    public static Exception MapRpcError(
        SupabaseDataException exception,
        string permissionMessage,
        IReadOnlyDictionary<string, Func<Exception>> knownMessages)
    {
        if (exception.DatabaseMessage is not null &&
            knownMessages.TryGetValue(exception.DatabaseMessage, out var factory))
        {
            return factory();
        }

        if (exception.ErrorCode == "42501" ||
            exception.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new UnauthorizedAccessException(permissionMessage, exception);
        }

        return exception;
    }

    internal sealed class ProfileRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("full_name")]
        public string? FullName { get; init; }

        [JsonPropertyName("email")]
        public string? Email { get; init; }

        [JsonPropertyName("role")]
        public string? Role { get; init; }

        [JsonPropertyName("status")]
        public string? Status { get; init; }

        [JsonPropertyName("created_at")]
        public DateTimeOffset CreatedAt { get; init; }
    }

    internal sealed class CopyRow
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

        [JsonPropertyName("books")]
        public BookRow? Book { get; init; }
    }

    internal sealed class BookRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("isbn")]
        public string? Isbn { get; init; }

        [JsonPropertyName("authors")]
        public string? Authors { get; init; }
    }

    internal sealed class IdRow
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }
    }
}
