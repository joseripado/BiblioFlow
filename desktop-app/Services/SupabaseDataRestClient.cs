using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services;

public sealed class SupabaseDataRestClient
{
    private const int MaximumPageSize = 1000;
    private const int MaximumRpcAttempts = 3;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false
    };

    private readonly HttpClient _httpClient;
    private readonly SupabaseConfiguration _configuration;
    private readonly IAuthenticationService _authenticationService;

    public SupabaseDataRestClient(
        HttpClient httpClient,
        SupabaseConfiguration configuration,
        IAuthenticationService authenticationService)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _authenticationService = authenticationService
                                 ?? throw new ArgumentNullException(nameof(authenticationService));
    }

    public async Task<SupabasePage<T>> GetPageAsync<T>(
        string resource,
        IReadOnlyDictionary<string, string> parameters,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = Math.Clamp(pageSize, 1, MaximumPageSize);
        var offset = ((long)normalizedPage - 1) * normalizedPageSize;
        if (offset > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(page), "The requested page is too large.");

        var query = parameters.ToDictionary(
            pair => pair.Key,
            pair => pair.Value,
            StringComparer.Ordinal);
        query["limit"] = normalizedPageSize.ToString(CultureInfo.InvariantCulture);
        query["offset"] = offset.ToString(CultureInfo.InvariantCulture);
        var firstPage = await GetPageCoreAsync<T>(resource, query, cancellationToken);
        var totalPages = firstPage.TotalCount == 0
            ? 1
            : (int)Math.Ceiling(firstPage.TotalCount / (double)normalizedPageSize);
        if (normalizedPage > totalPages)
        {
            var lastPage = parameters.ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.Ordinal);
            lastPage["limit"] = normalizedPageSize.ToString(CultureInfo.InvariantCulture);
            lastPage["offset"] = ((long)(totalPages - 1) * normalizedPageSize)
                .ToString(CultureInfo.InvariantCulture);
            var lastPageResponse = await GetPageCoreAsync<T>(resource, lastPage, cancellationToken);
            return new SupabasePage<T>(lastPageResponse.Items, firstPage.TotalCount, totalPages);
        }

        return new SupabasePage<T>(firstPage.Items, firstPage.TotalCount, normalizedPage);
    }

    public async Task<IReadOnlyList<T>> GetRowsAsync<T>(
        string resource,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, CreateUri(resource, parameters));
        using var response = await SendAsync(request, cancellationToken);
        return await ReadRowsAsync<T>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<T>> PostRowsAsync<T>(
        string resource,
        object body,
        IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        using var request = new HttpRequestMessage(HttpMethod.Post, CreateUri(resource, parameters))
        {
            Content = JsonContent.Create(body, body.GetType(), options: JsonOptions)
        };
        request.Headers.TryAddWithoutValidation("Prefer", "return=representation");
        using var response = await SendAsync(request, cancellationToken);
        return await ReadRowsAsync<T>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<T>> PatchRowsAsync<T>(
        string resource,
        object body,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        using var request = new HttpRequestMessage(new HttpMethod("PATCH"), CreateUri(resource, parameters))
        {
            Content = JsonContent.Create(body, body.GetType(), options: JsonOptions)
        };
        request.Headers.TryAddWithoutValidation("Prefer", "return=representation");
        using var response = await SendAsync(request, cancellationToken);
        return await ReadRowsAsync<T>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<T>> DeleteRowsAsync<T>(
        string resource,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, CreateUri(resource, parameters));
        request.Headers.TryAddWithoutValidation("Prefer", "return=representation");
        using var response = await SendAsync(request, cancellationToken);
        return await ReadRowsAsync<T>(response, cancellationToken);
    }

    public async Task InvokeRpcAsync(
        string functionName,
        object body,
        CancellationToken cancellationToken = default)
    {
        using var response = await SendRpcAsync(functionName, body, null, cancellationToken);
    }

    public Task<T> InvokeRpcAsync<T>(
        string functionName,
        object body,
        CancellationToken cancellationToken = default)
        where T : class =>
        InvokeRpcAsync<T>(functionName, body, null, cancellationToken);

    /// <summary>
    /// Calls an RPC; <paramref name="parameters"/> are sent as query parameters, for example
    /// a PostgREST <c>select</c> that embeds related rows in a function's table-typed result.
    /// </summary>
    public async Task<T> InvokeRpcAsync<T>(
        string functionName,
        object body,
        IReadOnlyDictionary<string, string>? parameters,
        CancellationToken cancellationToken = default)
        where T : class
    {
        using var response = await SendRpcAsync(functionName, body, parameters, cancellationToken);
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
                   ?? throw new SupabaseDataException(
                       response.StatusCode,
                       null,
                       "Supabase returned an empty RPC response.");
        }
        catch (JsonException)
        {
            throw new SupabaseDataException(
                response.StatusCode,
                null,
                "Supabase returned an invalid data response.");
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException)
        {
            throw new SupabaseDataException(
                HttpStatusCode.ServiceUnavailable,
                null,
                "Could not read the Supabase data response.");
        }
    }

    /// <summary>
    /// Registers a new Supabase Auth user through the public sign-up endpoint.
    /// Only the publishable key is sent: the operator's session is never used or replaced,
    /// and the tokens Supabase may return for the new user are discarded.
    /// Returns the new user's ID, or null when Supabase hides the result
    /// (for example, when the email is already registered and confirmation is enabled).
    /// </summary>
    public async Task<Guid?> SignUpUserAsync(
        string email,
        string password,
        string fullName,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(_configuration.ProjectUrl, "auth/v1/signup"))
        {
            Content = JsonContent.Create(
                new SignUpRequest(email, password, new SignUpMetadata(fullName)),
                options: JsonOptions)
        };
        request.Headers.TryAddWithoutValidation("apikey", _configuration.PublicKey);

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new SupabaseDataException(
                HttpStatusCode.ServiceUnavailable,
                null,
                "Could not connect to Supabase.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SupabaseDataException(
                HttpStatusCode.RequestTimeout,
                null,
                "The Supabase request timed out.");
        }

        using (response)
        {
            JsonElement root;
            try
            {
                using var document = await JsonDocument.ParseAsync(
                    await response.Content.ReadAsStreamAsync(cancellationToken),
                    cancellationToken: cancellationToken);
                root = document.RootElement.Clone();
            }
            catch (Exception exception) when (exception is JsonException or IOException or HttpRequestException)
            {
                if (!response.IsSuccessStatusCode)
                    throw CreateSignUpException(response.StatusCode, null);
                throw new SupabaseDataException(
                    response.StatusCode,
                    null,
                    "Supabase returned an invalid sign-up response.");
            }

            if (!response.IsSuccessStatusCode)
            {
                var errorCode = root.ValueKind == JsonValueKind.Object
                    ? ReadString(root, "error_code") ?? ReadString(root, "code")
                    : null;
                throw CreateSignUpException(response.StatusCode, errorCode);
            }

            if (root.ValueKind != JsonValueKind.Object)
                return null;

            // With auto-confirm the user is nested in a session; otherwise the user is the root object.
            var user = root.TryGetProperty("user", out var nested) && nested.ValueKind == JsonValueKind.Object
                ? nested
                : root;
            // Supabase returns an obfuscated user without identities for an already registered email.
            if (user.TryGetProperty("identities", out var identities) &&
                identities.ValueKind == JsonValueKind.Array &&
                identities.GetArrayLength() == 0)
            {
                return null;
            }

            return Guid.TryParse(ReadString(user, "id"), out var userId) && userId != Guid.Empty
                ? userId
                : null;
        }
    }

    private static SupabaseDataException CreateSignUpException(HttpStatusCode statusCode, string? errorCode)
    {
        var message = errorCode switch
        {
            "user_already_exists" or "email_exists" => "An account with this email address already exists.",
            "weak_password" => "The password is too weak. Use a longer password.",
            "email_address_invalid" or "validation_failed" => "Enter a valid email address.",
            "signup_disabled" or "email_provider_disabled" =>
                "New account registration is disabled in Supabase.",
            "over_email_send_rate_limit" or "over_request_rate_limit" =>
                "Too many accounts were created recently. Wait a moment and try again.",
            _ when statusCode == HttpStatusCode.TooManyRequests =>
                "Too many accounts were created recently. Wait a moment and try again.",
            _ => "Supabase could not create the account."
        };
        return new SupabaseDataException(statusCode, errorCode, message);
    }

    private sealed record SignUpRequest(
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("password")] string Password,
        [property: JsonPropertyName("data")] SignUpMetadata Data);

    private sealed record SignUpMetadata(
        [property: JsonPropertyName("full_name")] string FullName);

    /// <summary>
    /// Sends an RPC, retrying when PostgreSQL aborted it because of a deadlock, a serialization
    /// failure or a lock timeout. Each RPC runs in its own transaction, so an aborted attempt
    /// changed nothing and is safe to repeat.
    /// </summary>
    private async Task<HttpResponseMessage> SendRpcAsync(
        string functionName,
        object body,
        IReadOnlyDictionary<string, string>? parameters,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = CreateRpcRequest(functionName, body, parameters);
            try
            {
                return await SendAsync(request, cancellationToken);
            }
            catch (SupabaseDataException exception) when (
                attempt < MaximumRpcAttempts &&
                exception.ErrorCode is "40P01" or "40001" or "55P03")
            {
                await Task.Delay(TimeSpan.FromMilliseconds(150 * attempt), cancellationToken);
            }
        }
    }

    private HttpRequestMessage CreateRpcRequest(
        string functionName,
        object body,
        IReadOnlyDictionary<string, string>? parameters)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (string.IsNullOrWhiteSpace(functionName) ||
            !functionName.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'))
        {
            throw new ArgumentException("A valid Supabase RPC function name is required.", nameof(functionName));
        }

        return new HttpRequestMessage(HttpMethod.Post, CreateUri($"rpc/{functionName}", parameters))
        {
            Content = JsonContent.Create(body, body.GetType(), options: JsonOptions)
        };
    }

    private async Task<SupabasePage<T>> GetPageCoreAsync<T>(
        string resource,
        Dictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, CreateUri(resource, parameters));
        request.Headers.TryAddWithoutValidation("Prefer", "count=exact");
        using var response = await SendAsync(request, cancellationToken);
        var items = await ReadRowsAsync<T>(response, cancellationToken);
        var totalCount = ReadTotalCount(response);
        return new SupabasePage<T>(items, totalCount, 1);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        request.Headers.TryAddWithoutValidation("apikey", _configuration.PublicKey);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await _authenticationService.GetAccessTokenAsync(cancellationToken));

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new SupabaseDataException(
                HttpStatusCode.ServiceUnavailable,
                null,
                "Could not connect to Supabase.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SupabaseDataException(
                HttpStatusCode.RequestTimeout,
                null,
                "The Supabase request timed out.");
        }

        if (response.IsSuccessStatusCode)
            return response;

        try
        {
            var (errorCode, databaseMessage) = await ReadErrorAsync(response.Content, cancellationToken);
            throw CreateDataException(response.StatusCode, errorCode, databaseMessage);
        }
        finally
        {
            response.Dispose();
        }
    }

    private Uri CreateUri(string resource, IReadOnlyDictionary<string, string>? parameters)
    {
        if (string.IsNullOrWhiteSpace(resource) ||
            resource.StartsWith("/", StringComparison.Ordinal) ||
            resource.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("A valid Supabase REST resource is required.", nameof(resource));
        }

        var relativeUri = $"rest/v1/{resource}";
        if (parameters is not null && parameters.Count > 0)
        {
            var query = string.Join(
                "&",
                parameters.Select(pair =>
                    $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
            relativeUri += $"?{query}";
        }

        return new Uri(_configuration.ProjectUrl, relativeUri);
    }

    private static async Task<IReadOnlyList<T>> ReadRowsAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T[]>(JsonOptions, cancellationToken)
                   ?? [];
        }
        catch (JsonException)
        {
            throw new SupabaseDataException(
                response.StatusCode,
                null,
                "Supabase returned an invalid data response.");
        }
        catch (IOException)
        {
            throw new SupabaseDataException(
                HttpStatusCode.ServiceUnavailable,
                null,
                "Could not read the Supabase data response.");
        }
        catch (HttpRequestException)
        {
            throw new SupabaseDataException(
                HttpStatusCode.ServiceUnavailable,
                null,
                "Could not read the Supabase data response.");
        }
    }

    private static int ReadTotalCount(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Content-Range", out var values) &&
            !response.Content.Headers.TryGetValues("Content-Range", out values))
        {
            throw new SupabaseDataException(
                response.StatusCode,
                null,
                "Supabase did not return the exact result count needed for pagination.");
        }

        var range = values.FirstOrDefault();
        var separator = range?.LastIndexOf('/') ?? -1;
        if (separator < 0 ||
            !int.TryParse(
                range![(separator + 1)..],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var totalCount) ||
            totalCount < 0)
        {
            throw new SupabaseDataException(
                response.StatusCode,
                null,
                "Supabase returned invalid pagination metadata.");
        }

        return totalCount;
    }

    private static async Task<(string? Code, string? Message)> ReadErrorAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(
                await content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return (null, null);

            return (ReadString(document.RootElement, "code"), ReadString(document.RootElement, "message"));
        }
        catch (JsonException)
        {
            return (null, null);
        }
        catch (IOException)
        {
            return (null, null);
        }
    }

    private static string? ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static SupabaseDataException CreateDataException(
        HttpStatusCode statusCode,
        string? errorCode,
        string? databaseMessage)
    {
        var message = errorCode switch
        {
            "23505" => "A record with the same unique value already exists.",
            "23503" => "This record is referenced by other library data or has an invalid relationship.",
            "23514" => "The submitted data violates a database constraint.",
            "42501" => "Your account does not have permission to perform this operation.",
            _ when statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                "Your account does not have permission to perform this operation.",
            _ when statusCode == HttpStatusCode.BadRequest =>
                "Supabase rejected the request. Check the submitted data and try again.",
            _ => "Supabase could not complete the requested operation."
        };

        return new SupabaseDataException(statusCode, errorCode, message, databaseMessage);
    }
}

public sealed record SupabasePage<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page);

public sealed class SupabaseDataException(
    HttpStatusCode statusCode,
    string? errorCode,
    string message,
    string? databaseMessage = null) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
    public string? ErrorCode { get; } = errorCode;

    // Raw database error text, used only to classify known business-rule failures.
    // It is never shown to users directly.
    internal string? DatabaseMessage { get; } = databaseMessage;
}
