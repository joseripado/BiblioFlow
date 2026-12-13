using System.Net;
using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services;

/// <summary>
/// Reads profiles through PostgREST (RLS: own row, or every row for active staff)
/// and changes roles only through the set_profile_role RPC (active admins only).
/// Profile creation, deletion and status changes are not exposed by the database API.
/// </summary>
public sealed class SupabaseMemberService : IMemberService
{
    private const int RestPageSize = 1000;
    private const string ProfileSelect = "id,full_name,email,role,status,created_at";

    private readonly SupabaseDataRestClient _dataClient;
    private readonly IUserSessionService _userSessionService;

    public SupabaseMemberService(
        SupabaseDataRestClient dataClient,
        IUserSessionService userSessionService)
    {
        _dataClient = dataClient ?? throw new ArgumentNullException(nameof(dataClient));
        _userSessionService = userSessionService
                              ?? throw new ArgumentNullException(nameof(userSessionService));
    }

    public bool CanViewMemberDirectory
    {
        get
        {
            var current = _userSessionService.GetCurrentOperator();
            return current.Status == ProfileStatus.Active &&
                   current.RoleLabel is "Librarian" or "Admin";
        }
    }

    public bool CanChangeRoles
    {
        get
        {
            var current = _userSessionService.GetCurrentOperator();
            return current.Status == ProfileStatus.Active && current.RoleLabel == "Admin";
        }
    }

    public async Task<PagedResult<MemberProfile>> GetMembersAsync(
        MemberQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateQuery(query);
        EnsureCanViewDirectory();

        var parameters = new Dictionary<string, string>
        {
            ["select"] = ProfileSelect,
            ["order"] = $"{GetSortColumn(query.SortField)}.{(query.SortDescending ? "desc" : "asc")}" +
                        (query.SortField == MemberSortField.Id ? string.Empty : ",id.asc")
        };
        if (query.Role.HasValue)
            parameters["role"] = $"eq.{ToDatabaseRole(query.Role.Value)}";
        if (query.Status.HasValue)
            parameters["status"] = $"eq.{ToDatabaseStatus(query.Status.Value)}";
        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var pattern = QuoteFilterValue($"*{EscapeFilterText(query.SearchText.Trim())}*");
            parameters["or"] = $"(full_name.ilike.{pattern},email.ilike.{pattern})";
        }

        var pageSize = Math.Clamp(query.PageSize, 1, RestPageSize);
        var page = await _dataClient.GetPageAsync<ProfileRow>(
            "profiles",
            parameters,
            query.Page,
            pageSize,
            cancellationToken);

        return new PagedResult<MemberProfile>
        {
            Items = page.Items.Select(MapProfile).ToArray(),
            TotalCount = page.TotalCount,
            Page = page.Page,
            PageSize = pageSize
        };
    }

    public async Task<MemberProfile?> GetMemberByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewDirectory();
        return id == Guid.Empty ? null : await GetProfileRowAsync(id, cancellationToken);
    }

    public async Task<MemberProfile> GetCurrentProfileAsync(
        CancellationToken cancellationToken = default)
    {
        var userId = _userSessionService.GetCurrentOperator().UserId;
        if (userId == Guid.Empty)
            throw new UnauthorizedAccessException("An authenticated, active profile is required.");

        return await GetProfileRowAsync(userId, cancellationToken)
               ?? throw new KeyNotFoundException("Your account profile could not be found.");
    }

    public async Task<MemberProfile> SetMemberRoleAsync(
        Guid id,
        ProfileRole role,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(role))
            throw new ArgumentOutOfRangeException(nameof(role), "Select a valid member role.");
        if (id == Guid.Empty)
            throw new ArgumentException("A valid member ID is required.", nameof(id));
        if (!CanChangeRoles)
            throw new UnauthorizedAccessException("Only an active administrator can change member roles.");

        try
        {
            await _dataClient.InvokeRpcAsync(
                "set_profile_role",
                new SetRolePayload(id, ToDatabaseRole(role)),
                cancellationToken);
        }
        catch (SupabaseDataException exception)
        {
            throw MapRoleChangeException(exception);
        }

        return await GetProfileRowAsync(id, cancellationToken)
               ?? throw new KeyNotFoundException("The selected member could not be found.");
    }

    public Task<MemberProfile> SynchronizeSanctionStatusAsync(
        Guid id,
        bool hasActiveSanction,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            "Account statuses are managed by the library database and cannot be changed from the desktop application.");

    private async Task<MemberProfile?> GetProfileRowAsync(Guid id, CancellationToken cancellationToken)
    {
        var rows = await _dataClient.GetRowsAsync<ProfileRow>(
            "profiles",
            new Dictionary<string, string>
            {
                ["select"] = ProfileSelect,
                ["id"] = $"eq.{id:D}"
            },
            cancellationToken);
        return rows.Count switch
        {
            0 => null,
            1 => MapProfile(rows[0]),
            _ => throw InvalidData("Supabase returned more than one profile for the same ID.")
        };
    }

    private static Exception MapRoleChangeException(SupabaseDataException exception)
    {
        if (exception.ErrorCode == "42501" ||
            exception.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new UnauthorizedAccessException(
                "Only an active administrator can change member roles.",
                exception);
        }

        return exception.DatabaseMessage switch
        {
            "Profile not found" =>
                new KeyNotFoundException("The selected member could not be found.", exception),
            "Only active profiles can be assigned a staff role" =>
                new InvalidOperationException("Staff roles can only be assigned to active members.", exception),
            "At least one active admin must remain" =>
                new InvalidOperationException("At least one active administrator must remain.", exception),
            _ => exception
        };
    }

    private void EnsureCanViewDirectory()
    {
        if (!CanViewMemberDirectory)
            throw new UnauthorizedAccessException("Only active library staff can view the member directory.");
    }

    private static void ValidateQuery(MemberQuery query)
    {
        if (query.Page < 1)
            throw new ArgumentOutOfRangeException(nameof(query.Page), "Page must be greater than zero.");
        if (query.PageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(query.PageSize), "Page size must be greater than zero.");
        if (!Enum.IsDefined(query.SortField))
            throw new ArgumentOutOfRangeException(nameof(query.SortField), "Select a valid sort field.");
        if (query.Role.HasValue && !Enum.IsDefined(query.Role.Value))
            throw new ArgumentOutOfRangeException(nameof(query.Role), "Select a valid member role.");
        if (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
            throw new ArgumentOutOfRangeException(nameof(query.Status), "Select a valid account status.");
    }

    private static MemberProfile MapProfile(ProfileRow row)
    {
        if (!Guid.TryParse(row.Id, out var id) || id == Guid.Empty)
            throw InvalidData("Supabase returned an invalid profile ID.");
        if (string.IsNullOrWhiteSpace(row.FullName))
            throw InvalidData("Supabase returned an invalid profile name.");

        return new MemberProfile
        {
            Id = id,
            FullName = row.FullName,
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

    private static string GetSortColumn(MemberSortField field) => field switch
    {
        MemberSortField.Id => "id",
        MemberSortField.Email => "email",
        MemberSortField.Role => "role",
        MemberSortField.Status => "status",
        MemberSortField.CreatedAt => "created_at",
        _ => "full_name"
    };

    private static string ToDatabaseRole(ProfileRole role) => role switch
    {
        ProfileRole.Member => "member",
        ProfileRole.Librarian => "librarian",
        ProfileRole.Admin => "admin",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Select a valid member role.")
    };

    private static string ToDatabaseStatus(ProfileStatus status) => status switch
    {
        ProfileStatus.Active => "active",
        ProfileStatus.Sanctioned => "sanctioned",
        ProfileStatus.Deregistered => "deregistered",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Select a valid account status.")
    };

    private static string QuoteFilterValue(string value) => $"\"{value}\"";

    private static string EscapeFilterText(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal)
            .Replace("*", "\\*", StringComparison.Ordinal);

    private static SupabaseDataException InvalidData(string message) =>
        new(HttpStatusCode.OK, null, message);

    private sealed record SetRolePayload(
        [property: JsonPropertyName("p_user_id")] Guid UserId,
        [property: JsonPropertyName("p_role")] string Role);

    private sealed class ProfileRow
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
}
