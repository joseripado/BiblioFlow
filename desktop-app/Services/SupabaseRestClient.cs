using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Authentication;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services;

public sealed class SupabaseRestClient : ISupabaseAuthApi
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false
    };

    private readonly HttpClient _httpClient;
    private readonly SupabaseConfiguration _configuration;
    private readonly TimeProvider _timeProvider;

    public SupabaseRestClient(
        HttpClient httpClient,
        SupabaseConfiguration configuration,
        TimeProvider timeProvider)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<StoredSupabaseSession> SignInAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(_configuration.ProjectUrl, "auth/v1/token?grant_type=password"))
        {
            Content = JsonContent.Create(new PasswordGrantRequest(email, password), options: JsonOptions)
        };
        AddApiKey(request);

        using var response = await SendAsync(request, RequestKind.PasswordGrant, cancellationToken);
        return await ReadSessionAsync(response, null, cancellationToken);
    }

    public async Task<StoredSupabaseSession> RefreshAsync(
        StoredSupabaseSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(_configuration.ProjectUrl, "auth/v1/token?grant_type=refresh_token"))
        {
            Content = JsonContent.Create(new RefreshGrantRequest(session.RefreshToken), options: JsonOptions)
        };
        AddApiKey(request);

        using var response = await SendAsync(request, RequestKind.RefreshGrant, cancellationToken);
        return await ReadSessionAsync(response, session, cancellationToken);
    }

    public async Task SignOutAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(_configuration.ProjectUrl, "auth/v1/logout"));
        AddApiKey(request);
        AddAccessToken(request, accessToken);

        using var response = await SendAsync(request, RequestKind.SignOut, cancellationToken);
    }

    public async Task<SupabaseProfile?> GetProfileAsync(
        Guid userId,
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        var uri = new Uri(
            _configuration.ProjectUrl,
            $"rest/v1/profiles?id=eq.{userId:D}&select=id,full_name,email,role,status");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        AddApiKey(request);
        AddAccessToken(request, accessToken);

        using var response = await SendAsync(request, RequestKind.ProfileRead, cancellationToken);
        ProfileResponse[] profiles;
        try
        {
            profiles = await response.Content.ReadFromJsonAsync<ProfileResponse[]>(
                           JsonOptions,
                           cancellationToken)
                       ?? [];
        }
        catch (JsonException)
        {
            throw new SupabaseApiException(
                SupabaseApiFailure.InvalidResponse,
                "Supabase returned an invalid profile response.");
        }
        catch (IOException)
        {
            throw new SupabaseApiException(
                SupabaseApiFailure.NetworkUnavailable,
                "Could not read the Supabase profile response.");
        }
        catch (HttpRequestException)
        {
            throw new SupabaseApiException(
                SupabaseApiFailure.NetworkUnavailable,
                "Could not read the Supabase profile response.");
        }

        if (profiles.Length == 0)
            return null;
        if (profiles.Length != 1 ||
            !Guid.TryParse(profiles[0].Id, out var profileId) ||
            profileId != userId ||
            string.IsNullOrWhiteSpace(profiles[0].FullName) ||
            !TryParseRole(profiles[0].Role, out var role) ||
            !TryParseStatus(profiles[0].Status, out var status))
        {
            throw new SupabaseApiException(
                SupabaseApiFailure.InvalidResponse,
                "The Supabase profile could not be validated.");
        }

        return new SupabaseProfile(
            profileId,
            profiles[0].FullName!,
            profiles[0].Email,
            role,
            status);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        RequestKind requestKind,
        CancellationToken cancellationToken)
    {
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
            throw new SupabaseApiException(
                SupabaseApiFailure.NetworkUnavailable,
                "Could not connect to Supabase.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SupabaseApiException(
                SupabaseApiFailure.NetworkUnavailable,
                "The Supabase request timed out.");
        }

        if (response.IsSuccessStatusCode)
            return response;

        var errorCode = await ReadErrorCodeAsync(response.Content, cancellationToken);
        var failure = GetFailure(response.StatusCode, requestKind, errorCode);
        response.Dispose();
        throw new SupabaseApiException(failure, GetSafeFailureMessage(failure));
    }

    private async Task<StoredSupabaseSession> ReadSessionAsync(
        HttpResponseMessage response,
        StoredSupabaseSession? previousSession,
        CancellationToken cancellationToken)
    {
        TokenResponse? tokenResponse;
        try
        {
            tokenResponse = await response.Content.ReadFromJsonAsync<TokenResponse>(
                JsonOptions,
                cancellationToken);
        }
        catch (JsonException)
        {
            throw new SupabaseApiException(
                SupabaseApiFailure.InvalidResponse,
                "Supabase returned an invalid authentication response.");
        }
        catch (IOException)
        {
            throw new SupabaseApiException(
                SupabaseApiFailure.NetworkUnavailable,
                "Could not read the Supabase authentication response.");
        }
        catch (HttpRequestException)
        {
            throw new SupabaseApiException(
                SupabaseApiFailure.NetworkUnavailable,
                "Could not read the Supabase authentication response.");
        }

        if (string.IsNullOrWhiteSpace(tokenResponse?.AccessToken) ||
            string.IsNullOrWhiteSpace(tokenResponse.RefreshToken) ||
            tokenResponse.ExpiresIn <= 0 ||
            tokenResponse.ExpiresIn > 31_536_000)
        {
            throw new SupabaseApiException(
                SupabaseApiFailure.InvalidResponse,
                "Supabase returned an invalid authentication response.");
        }

        var userId = previousSession?.UserId;
        var email = previousSession?.Email;
        if (tokenResponse.User?.Id is { Length: > 0 } responseUserId)
        {
            if (!Guid.TryParse(responseUserId, out var parsedUserId) ||
                (userId.HasValue && userId.Value != parsedUserId))
            {
                throw new SupabaseApiException(
                    SupabaseApiFailure.InvalidResponse,
                    "Supabase returned an invalid authentication response.");
            }

            userId = parsedUserId;
        }

        if (tokenResponse.User?.Email is { Length: > 0 } responseEmail)
            email = responseEmail;

        if (!userId.HasValue || userId == Guid.Empty)
        {
            throw new SupabaseApiException(
                SupabaseApiFailure.InvalidResponse,
                "Supabase did not return a valid user identity.");
        }

        return new StoredSupabaseSession(
            tokenResponse.AccessToken,
            tokenResponse.RefreshToken,
            _timeProvider.GetUtcNow().AddSeconds(tokenResponse.ExpiresIn),
            userId.Value,
            email);
    }

    private static async Task<string?> ReadErrorCodeAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(
                await content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);
            foreach (var propertyName in new[] { "error_code", "code", "error" })
            {
                if (document.RootElement.TryGetProperty(propertyName, out var value) &&
                    value.ValueKind == JsonValueKind.String)
                {
                    return value.GetString();
                }
            }
        }
        catch (JsonException)
        {
        }
        catch (IOException)
        {
        }

        return null;
    }

    private static SupabaseApiFailure GetFailure(
        HttpStatusCode statusCode,
        RequestKind requestKind,
        string? errorCode)
    {
        if (requestKind == RequestKind.PasswordGrant &&
            (statusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized ||
             string.Equals(errorCode, "invalid_credentials", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(errorCode, "invalid_grant", StringComparison.OrdinalIgnoreCase)))
        {
            return SupabaseApiFailure.InvalidCredentials;
        }

        if (requestKind == RequestKind.RefreshGrant &&
            statusCode == HttpStatusCode.BadRequest)
        {
            return SupabaseApiFailure.InvalidSession;
        }

        if (statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ||
            string.Equals(errorCode, "refresh_token_not_found", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(errorCode, "invalid_grant", StringComparison.OrdinalIgnoreCase))
        {
            return SupabaseApiFailure.InvalidSession;
        }

        return SupabaseApiFailure.ServiceUnavailable;
    }

    private static string GetSafeFailureMessage(SupabaseApiFailure failure) => failure switch
    {
        SupabaseApiFailure.InvalidCredentials => "The email or password is incorrect.",
        SupabaseApiFailure.InvalidSession => "The saved session is no longer valid.",
        SupabaseApiFailure.NetworkUnavailable => "Could not connect to Supabase.",
        SupabaseApiFailure.InvalidResponse => "Supabase returned an invalid response.",
        _ => "Supabase is temporarily unavailable."
    };

    private void AddApiKey(HttpRequestMessage request) =>
        request.Headers.TryAddWithoutValidation("apikey", _configuration.PublicKey);

    private static void AddAccessToken(HttpRequestMessage request, string accessToken) =>
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

    private static bool TryParseRole(string? value, out ProfileRole role)
    {
        role = value switch
        {
            "member" => ProfileRole.Member,
            "librarian" => ProfileRole.Librarian,
            "admin" => ProfileRole.Admin,
            _ => (ProfileRole)(-1)
        };
        return Enum.IsDefined(role);
    }

    private static bool TryParseStatus(string? value, out ProfileStatus status)
    {
        status = value switch
        {
            "active" => ProfileStatus.Active,
            "sanctioned" => ProfileStatus.Sanctioned,
            "deregistered" => ProfileStatus.Deregistered,
            _ => (ProfileStatus)(-1)
        };
        return Enum.IsDefined(status);
    }

    private enum RequestKind
    {
        PasswordGrant,
        RefreshGrant,
        SignOut,
        ProfileRead
    }

    private sealed record PasswordGrantRequest(
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("password")] string Password);

    private sealed record RefreshGrantRequest(
        [property: JsonPropertyName("refresh_token")] string RefreshToken);

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; init; }

        [JsonPropertyName("refresh_token")]
        public string? RefreshToken { get; init; }

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; init; }

        [JsonPropertyName("user")]
        public TokenUserResponse? User { get; init; }
    }

    private sealed class TokenUserResponse
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }

        [JsonPropertyName("email")]
        public string? Email { get; init; }
    }

    private sealed class ProfileResponse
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
    }
}
