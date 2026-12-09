using System.Net;
using System.Net.Http;
using System.IO;
using System.Text;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Authentication;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.Services.Mock;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class SupabaseAuthenticationTests
{
    private static readonly Guid UserId = Guid.Parse("b941f2dc-7a41-4614-a792-e8f2f25a7301");
    private static readonly DateTimeOffset Now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SignIn_WithActiveProfile_PersistsSessionAndExposesRole()
    {
        var storage = new MemoryTokenStorage();
        var api = new FakeAuthApi
        {
            Profile = Profile(ProfileRole.Librarian)
        };
        var userSession = new AuthenticatedUserSessionService();
        var service = CreateService(api, storage, userSession);

        var result = await service.SignInAsync(" librarian@example.com ", "password");

        Assert.True(result.Succeeded);
        Assert.Equal("librarian@example.com", api.LastSignInEmail);
        Assert.Equal("BiblioFlow User", userSession.GetCurrentOperator().FullName);
        Assert.Equal("Librarian", userSession.GetCurrentOperator().RoleLabel);
        Assert.Equal(api.Session, storage.Session);
    }

    [Fact]
    public async Task SignIn_WithInvalidCredentials_DoesNotEstablishSession()
    {
        var storage = new MemoryTokenStorage();
        var api = new FakeAuthApi
        {
            SignInFailure = new SupabaseApiException(
                SupabaseApiFailure.InvalidCredentials,
                "The email or password is incorrect.")
        };
        var userSession = new AuthenticatedUserSessionService();
        var service = CreateService(api, storage, userSession);

        var result = await service.SignInAsync("user@example.com", "wrong-password");

        Assert.False(result.Succeeded);
        Assert.Contains("incorrect", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Null(storage.Session);
        Assert.Throws<UnauthorizedAccessException>(userSession.GetCurrentOperator);
    }

    [Fact]
    public async Task SignIn_WhenProfileIsMissing_DeniesAccessAndSignsOutRemoteSession()
    {
        var api = new FakeAuthApi { Profile = null };
        var userSession = new AuthenticatedUserSessionService();
        var service = CreateService(api, new MemoryTokenStorage(), userSession);

        var result = await service.SignInAsync("user@example.com", "password");

        Assert.False(result.Succeeded);
        Assert.Contains("No profile", result.ErrorMessage);
        Assert.Equal(1, api.SignOutCount);
        Assert.Throws<UnauthorizedAccessException>(userSession.GetCurrentOperator);
    }

    [Fact]
    public async Task SignIn_WhenProfileIsInactive_DeniesAccess()
    {
        var api = new FakeAuthApi
        {
            Profile = Profile(ProfileRole.Admin, ProfileStatus.Sanctioned)
        };
        var userSession = new AuthenticatedUserSessionService();
        var service = CreateService(api, new MemoryTokenStorage(), userSession);

        var result = await service.SignInAsync("user@example.com", "password");

        Assert.False(result.Succeeded);
        Assert.Contains("not active", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, api.SignOutCount);
        Assert.Throws<UnauthorizedAccessException>(userSession.GetCurrentOperator);
    }

    [Theory]
    [InlineData(ProfileRole.Member, "Member")]
    [InlineData(ProfileRole.Librarian, "Librarian")]
    [InlineData(ProfileRole.Admin, "Admin")]
    public async Task SignIn_ExposesTheRetrievedSupportedRole(ProfileRole role, string expectedLabel)
    {
        var userSession = new AuthenticatedUserSessionService();
        var service = CreateService(
            new FakeAuthApi { Profile = Profile(role) },
            new MemoryTokenStorage(),
            userSession);

        var result = await service.SignInAsync("user@example.com", "password");

        Assert.True(result.Succeeded);
        Assert.Equal(expectedLabel, userSession.GetCurrentOperator().RoleLabel);
    }

    [Fact]
    public async Task RestoreSession_ValidatesAndRestoresPersistedSession()
    {
        var session = CreateSession(Now.AddHours(1));
        var storage = new MemoryTokenStorage { Session = session };
        var api = new FakeAuthApi { Profile = Profile(ProfileRole.Admin) };
        var userSession = new AuthenticatedUserSessionService();
        var service = CreateService(api, storage, userSession);

        var result = await service.RestoreSessionAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(UserId, api.LastProfileUserId);
        Assert.Equal("Admin", userSession.GetCurrentOperator().RoleLabel);
    }

    [Fact]
    public async Task RestoreSession_WithExpiredAccessToken_RefreshesAndStoresRotatedTokens()
    {
        var expiredSession = CreateSession(Now.AddSeconds(-1));
        var refreshedSession = CreateSession(Now.AddHours(1), "new-access", "new-refresh");
        var storage = new MemoryTokenStorage { Session = expiredSession };
        var api = new FakeAuthApi
        {
            Profile = Profile(ProfileRole.Member),
            RefreshedSession = refreshedSession
        };
        var userSession = new AuthenticatedUserSessionService();
        var service = CreateService(api, storage, userSession);

        var result = await service.RestoreSessionAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(expiredSession, api.LastRefreshSession);
        Assert.Equal(refreshedSession, storage.Session);
        Assert.Equal("new-access", api.LastProfileAccessToken);
    }

    [Fact]
    public async Task RestoreSession_WhenRefreshFails_ClearsPersistedSessionAndDeniesAccess()
    {
        var storage = new MemoryTokenStorage { Session = CreateSession(Now.AddSeconds(-1)) };
        var api = new FakeAuthApi
        {
            RefreshFailure = new SupabaseApiException(
                SupabaseApiFailure.InvalidSession,
                "The saved session is no longer valid.")
        };
        var userSession = new AuthenticatedUserSessionService();
        var service = CreateService(api, storage, userSession);

        var result = await service.RestoreSessionAsync();

        Assert.False(result.Succeeded);
        Assert.Null(storage.Session);
        Assert.Throws<UnauthorizedAccessException>(userSession.GetCurrentOperator);
    }

    [Fact]
    public async Task SignOut_ClearsLocalSessionEvenWhenRemoteSignOutFails()
    {
        var storage = new MemoryTokenStorage { Session = CreateSession(Now.AddHours(1)) };
        var api = new FakeAuthApi
        {
            Profile = Profile(ProfileRole.Admin),
            SignOutFailure = new SupabaseApiException(
                SupabaseApiFailure.NetworkUnavailable,
                "Could not connect to Supabase.")
        };
        var userSession = new AuthenticatedUserSessionService();
        var service = CreateService(api, storage, userSession);
        Assert.True((await service.RestoreSessionAsync()).Succeeded);

        await service.SignOutAsync();

        Assert.Null(storage.Session);
        Assert.Equal(1, api.SignOutCount);
        Assert.Throws<UnauthorizedAccessException>(userSession.GetCurrentOperator);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetAccessTokenAsync());
    }

    [Fact]
    public async Task GetAccessToken_WithoutAuthentication_RejectsAccess()
    {
        var service = CreateService(
            new FakeAuthApi(),
            new MemoryTokenStorage(),
            new AuthenticatedUserSessionService());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetAccessTokenAsync());
    }

    [Fact]
    public async Task GetAccessToken_WhenProfileBecomesInactiveAfterRefresh_DeniesAccess()
    {
        var storage = new MemoryTokenStorage { Session = CreateSession(Now.AddHours(1)) };
        var api = new FakeAuthApi { Profile = Profile(ProfileRole.Librarian) };
        var userSession = new AuthenticatedUserSessionService();
        var timeProvider = new FixedTimeProvider(Now);
        var service = new SupabaseAuthenticationService(
            api,
            storage,
            userSession,
            timeProvider,
            NullLogger<SupabaseAuthenticationService>.Instance);
        Assert.True((await service.RestoreSessionAsync()).Succeeded);

        api.Profile = Profile(ProfileRole.Librarian, ProfileStatus.Sanctioned);
        timeProvider.Advance(TimeSpan.FromHours(1));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetAccessTokenAsync());

        Assert.Null(storage.Session);
        Assert.Throws<UnauthorizedAccessException>(userSession.GetCurrentOperator);
    }

    [Fact]
    public async Task SignIn_WithInvalidEmail_DoesNotCallSupabase()
    {
        var api = new FakeAuthApi();
        var service = CreateService(
            api,
            new MemoryTokenStorage(),
            new AuthenticatedUserSessionService());

        var result = await service.SignInAsync("not-an-email", "password");

        Assert.False(result.Succeeded);
        Assert.Equal(0, api.SignInCount);
    }

    [Fact]
    public async Task RestClient_UsesPublicKeyAndBearerTokenForProfileRead()
    {
        var handler = new QueueHttpMessageHandler(
            request =>
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal(
                    "/auth/v1/token?grant_type=password",
                    request.RequestUri!.PathAndQuery);
                Assert.Equal("sb_publishable_test", request.Headers.GetValues("apikey").Single());
                return JsonResponse(
                    """{"access_token":"access-token","refresh_token":"refresh-token","expires_in":3600,"user":{"id":"b941f2dc-7a41-4614-a792-e8f2f25a7301","email":"user@example.com"}}""");
            },
            request =>
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal(
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "access-token"),
                    request.Headers.Authorization);
                Assert.Contains("id=eq." + UserId.ToString("D"), request.RequestUri!.Query);
                return JsonResponse(
                    """[{"id":"b941f2dc-7a41-4614-a792-e8f2f25a7301","full_name":"BiblioFlow User","email":"user@example.com","role":"admin","status":"active"}]""");
            });
        using var httpClient = new HttpClient(handler);
        var client = new SupabaseRestClient(
            httpClient,
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_test"),
            new FixedTimeProvider(Now));

        var session = await client.SignInAsync("user@example.com", "password");
        var profile = await client.GetProfileAsync(UserId, session.AccessToken);

        Assert.NotNull(profile);
        Assert.Equal(ProfileRole.Admin, profile.Role);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public void SupabaseConfiguration_RejectsSecretKeysAndAcceptsPublishableKeys()
    {
        Assert.Throws<SupabaseConfigurationException>(
            () => new SupabaseConfiguration("https://example.supabase.co", "sb_secret_test"));

        var configuration = new SupabaseConfiguration(
            "https://example.supabase.co",
            "sb_publishable_test");

        Assert.Equal("https://example.supabase.co/", configuration.ProjectUrl.AbsoluteUri);
    }

    [Fact]
    public async Task WindowsTokenStorage_ProtectsSessionAndCanClearIt()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"BiblioFlow.AuthTests.{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "session.dat");
        var storage = new WindowsDpapiTokenStorage(path);
        var session = CreateSession(Now.AddHours(1));

        try
        {
            await storage.SaveAsync(session);

            var storedBytes = await File.ReadAllBytesAsync(path);
            Assert.False(Encoding.UTF8.GetString(storedBytes).Contains(
                session.AccessToken,
                StringComparison.Ordinal));
            Assert.Equal(session, await storage.ReadAsync());

            await storage.ClearAsync();

            Assert.False(File.Exists(path));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ConfiguredComposition_KeepsBusinessModulesOnMockServices()
    {
        using var provider = CompositionRoot.BuildForSupabase(
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_test"));

        Assert.IsType<MockBookService>(provider.GetRequiredService<IBookService>());
        Assert.IsType<MockCopyService>(provider.GetRequiredService<ICopyService>());
        Assert.IsType<MockLoanService>(provider.GetRequiredService<ILoanService>());
        Assert.IsType<SupabaseBookService>(provider.GetRequiredService<SupabaseBookService>());
        Assert.IsType<SupabaseCopyService>(provider.GetRequiredService<SupabaseCopyService>());
        Assert.IsType<AuthenticatedUserSessionService>(
            provider.GetRequiredService<IUserSessionService>());
    }

    private static SupabaseAuthenticationService CreateService(
        FakeAuthApi api,
        MemoryTokenStorage storage,
        AuthenticatedUserSessionService userSession) =>
        new(
            api,
            storage,
            userSession,
            new FixedTimeProvider(Now),
            NullLogger<SupabaseAuthenticationService>.Instance);

    private static SupabaseProfile Profile(
        ProfileRole role,
        ProfileStatus status = ProfileStatus.Active) =>
        new(UserId, "BiblioFlow User", "user@example.com", role, status);

    private static StoredSupabaseSession CreateSession(
        DateTimeOffset expiresAt,
        string accessToken = "access-token",
        string refreshToken = "refresh-token") =>
        new(accessToken, refreshToken, expiresAt, UserId, "user@example.com");

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class FakeAuthApi : ISupabaseAuthApi
    {
        public StoredSupabaseSession Session { get; set; } = CreateSession(Now.AddHours(1));
        public StoredSupabaseSession? RefreshedSession { get; set; }
        public SupabaseProfile? Profile { get; set; }
        public SupabaseApiException? SignInFailure { get; set; }
        public SupabaseApiException? RefreshFailure { get; set; }
        public SupabaseApiException? SignOutFailure { get; set; }
        public int SignInCount { get; private set; }
        public int SignOutCount { get; private set; }
        public StoredSupabaseSession? LastRefreshSession { get; private set; }
        public Guid? LastProfileUserId { get; private set; }
        public string? LastProfileAccessToken { get; private set; }
        public string? LastSignInEmail { get; private set; }

        public Task<StoredSupabaseSession> SignInAsync(
            string email,
            string password,
            CancellationToken cancellationToken = default)
        {
            SignInCount++;
            LastSignInEmail = email;
            return SignInFailure is null
                ? Task.FromResult(Session)
                : Task.FromException<StoredSupabaseSession>(SignInFailure);
        }

        public Task<StoredSupabaseSession> RefreshAsync(
            StoredSupabaseSession session,
            CancellationToken cancellationToken = default)
        {
            LastRefreshSession = session;
            if (RefreshFailure is not null)
                return Task.FromException<StoredSupabaseSession>(RefreshFailure);
            return Task.FromResult(RefreshedSession ?? Session);
        }

        public Task SignOutAsync(
            string accessToken,
            CancellationToken cancellationToken = default)
        {
            SignOutCount++;
            return SignOutFailure is null
                ? Task.CompletedTask
                : Task.FromException(SignOutFailure);
        }

        public Task<SupabaseProfile?> GetProfileAsync(
            Guid userId,
            string accessToken,
            CancellationToken cancellationToken = default)
        {
            LastProfileUserId = userId;
            LastProfileAccessToken = accessToken;
            return Task.FromResult(Profile);
        }
    }

    private sealed class MemoryTokenStorage : ISecureTokenStorage
    {
        public StoredSupabaseSession? Session { get; set; }

        public Task<StoredSupabaseSession?> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Session);

        public Task SaveAsync(
            StoredSupabaseSession session,
            CancellationToken cancellationToken = default)
        {
            Session = session;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            Session = null;
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Current { get; private set; } = now;
        public override DateTimeOffset GetUtcNow() => Current;
        public void Advance(TimeSpan amount) => Current = Current.Add(amount);
    }

    private sealed class QueueHttpMessageHandler(
        params Func<HttpRequestMessage, HttpResponseMessage>[] responses) : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responses = new(responses);
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(_responses.Dequeue()(request));
        }
    }
}
