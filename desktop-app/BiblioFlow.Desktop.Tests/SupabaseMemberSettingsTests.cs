using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.Services.Mock;
using BiblioFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class SupabaseMemberSettingsTests
{
    private static readonly Guid CurrentUserId = Guid.Parse("2fbbd37f-0348-4f85-8fd5-173dcae4e63e");
    private static readonly Guid MemberId = Guid.Parse("6b0e8f5c-5f3e-4f61-9a0c-1d2e3f4a5b6c");

    [Fact]
    public async Task GetMembers_SendsFiltersSortingAndPaginationAndMapsProfiles()
    {
        HttpRequestMessage? captured = null;
        using var httpClient = CreateHttpClient(request =>
        {
            captured = request;
            return Page(
                $"[{ProfileJson(MemberId, "Ana, (R&D)", "member", "sanctioned")}]",
                "10-10/11");
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Librarian"));

        var result = await service.GetMembersAsync(new MemberQuery
        {
            SearchText = "Ana, (R&D)",
            Role = ProfileRole.Member,
            Status = ProfileStatus.Sanctioned,
            SortField = MemberSortField.CreatedAt,
            SortDescending = true,
            Page = 2,
            PageSize = 10
        });

        Assert.NotNull(captured);
        AssertAuthenticated(captured!);
        Assert.Equal(HttpMethod.Get, captured!.Method);
        Assert.EndsWith("/rest/v1/profiles", captured.RequestUri!.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal("count=exact", captured.Headers.GetValues("Prefer").Single());
        var query = DecodeQuery(captured.RequestUri.Query);
        Assert.Contains("select=id,full_name,email,role,status,created_at", query);
        Assert.Contains("role=eq.member", query);
        Assert.Contains("status=eq.sanctioned", query);
        Assert.Contains("order=created_at.desc,id.asc", query);
        Assert.Contains("limit=10", query);
        Assert.Contains("offset=10", query);
        Assert.Contains("or=(full_name.ilike.\"*Ana\\, \\(R&D\\)*\",email.ilike.\"*Ana\\, \\(R&D\\)*\")", query);

        Assert.Equal(11, result.TotalCount);
        Assert.Equal(2, result.Page);
        var member = Assert.Single(result.Items);
        Assert.Equal(MemberId, member.Id);
        Assert.Equal(ProfileRole.Member, member.Role);
        Assert.Equal(ProfileStatus.Sanctioned, member.Status);
        Assert.Equal("ana@example.org", member.Email);
    }

    [Fact]
    public async Task Directory_IsRestrictedToActiveStaffBeforeAnyRequest()
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            calls++;
            return Page("[]", "*/0");
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Member"));

        Assert.False(service.CanViewMemberDirectory);
        Assert.False(service.CanChangeRoles);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetMembersAsync(new MemberQuery()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetMemberByIdAsync(MemberId));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task UnsupportedProfileValues_AreRejected()
    {
        using var httpClient = CreateHttpClient(_ =>
            JsonResponse($"[{ProfileJson(MemberId, "Ana", "superuser", "active")}]"));
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Admin"));

        await Assert.ThrowsAsync<SupabaseDataException>(() => service.GetMemberByIdAsync(MemberId));
    }

    [Fact]
    public async Task SetMemberRole_CallsSetProfileRoleRpcAndReloadsProfile()
    {
        var requests = new List<(HttpMethod Method, string Path, string Query, string? Body)>();
        using var httpClient = CreateHttpClient(async request =>
        {
            AssertAuthenticated(request);
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync();
            requests.Add((request.Method, request.RequestUri!.AbsolutePath, DecodeQuery(request.RequestUri.Query), body));
            return request.Method == HttpMethod.Post
                ? new HttpResponseMessage(HttpStatusCode.NoContent)
                : JsonResponse($"[{ProfileJson(MemberId, "Ana", "librarian", "active")}]");
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Admin"));

        var updated = await service.SetMemberRoleAsync(MemberId, ProfileRole.Librarian);

        Assert.Equal(ProfileRole.Librarian, updated.Role);
        Assert.Equal(2, requests.Count);
        Assert.Equal(HttpMethod.Post, requests[0].Method);
        Assert.EndsWith("/rest/v1/rpc/set_profile_role", requests[0].Path, StringComparison.Ordinal);
        using (var json = JsonDocument.Parse(requests[0].Body!))
        {
            Assert.Equal(MemberId.ToString("D"), json.RootElement.GetProperty("p_user_id").GetString());
            Assert.Equal("librarian", json.RootElement.GetProperty("p_role").GetString());
            Assert.Equal(2, json.RootElement.EnumerateObject().Count());
        }

        Assert.Equal(HttpMethod.Get, requests[1].Method);
        Assert.EndsWith("/rest/v1/profiles", requests[1].Path, StringComparison.Ordinal);
        Assert.Contains($"id=eq.{MemberId:D}", requests[1].Query);
    }

    [Theory]
    [InlineData("Member", ProfileStatus.Active)]
    [InlineData("Admin", ProfileStatus.Sanctioned)]
    [InlineData("Librarian", ProfileStatus.Sanctioned)]
    public async Task SetMemberRole_RequiresActiveStaffBeforeCallingRpc(string role, ProfileStatus status)
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session(role, status));

        Assert.False(service.CanChangeRoles);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.SetMemberRoleAsync(MemberId, ProfileRole.Admin));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Librarian_CanOnlySwitchOtherProfilesBetweenMemberAndLibrarian()
    {
        var requests = new List<(HttpMethod Method, string Path, string? Body)>();
        using var httpClient = CreateHttpClient(async request =>
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync();
            requests.Add((request.Method, request.RequestUri!.AbsolutePath, body));
            return request.Method == HttpMethod.Post
                ? new HttpResponseMessage(HttpStatusCode.NoContent)
                : JsonResponse($"[{ProfileJson(MemberId, "Ana", "librarian", "active")}]");
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Librarian"));
        MemberProfile Profile(Guid id, ProfileRole role) => new()
        {
            Id = id,
            FullName = "Someone",
            Role = role,
            Status = ProfileStatus.Active
        };

        Assert.True(service.CanChangeRoles);
        Assert.Equal(
            [ProfileRole.Member, ProfileRole.Librarian],
            service.GetAssignableRoles(Profile(MemberId, ProfileRole.Member)));
        Assert.Empty(service.GetAssignableRoles(Profile(MemberId, ProfileRole.Admin)));
        Assert.Empty(service.GetAssignableRoles(Profile(CurrentUserId, ProfileRole.Librarian)));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.SetMemberRoleAsync(MemberId, ProfileRole.Admin));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SetMemberRoleAsync(CurrentUserId, ProfileRole.Member));
        Assert.Empty(requests);

        var updated = await service.SetMemberRoleAsync(MemberId, ProfileRole.Librarian);

        Assert.Equal(ProfileRole.Librarian, updated.Role);
        Assert.EndsWith("/rest/v1/rpc/set_profile_role", requests[0].Path, StringComparison.Ordinal);
        Assert.Contains("\"p_role\":\"librarian\"", requests[0].Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "P0001", "At least one active admin must remain", typeof(InvalidOperationException), "At least one active administrator must remain.")]
    [InlineData(HttpStatusCode.BadRequest, "P0001", "Only active profiles can be assigned a staff role", typeof(InvalidOperationException), "Staff roles can only be assigned to active members.")]
    [InlineData(HttpStatusCode.BadRequest, "P0001", "Profile not found", typeof(KeyNotFoundException), "The selected member could not be found.")]
    [InlineData(HttpStatusCode.Forbidden, "42501", "Only active library staff can change profile roles", typeof(UnauthorizedAccessException), "Only active library staff can change member roles.")]
    [InlineData(HttpStatusCode.Forbidden, "42501", "Librarians can only switch members and librarians", typeof(UnauthorizedAccessException), "Librarians can only change roles between member and librarian.")]
    [InlineData(HttpStatusCode.BadRequest, "P0001", "You cannot change your own role", typeof(InvalidOperationException), "You cannot change your own role.")]
    public async Task SetMemberRole_MapsRpcBusinessRuleErrors(
        HttpStatusCode statusCode,
        string code,
        string databaseMessage,
        Type expectedException,
        string expectedMessage)
    {
        using var httpClient = CreateHttpClient(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { code, message = databaseMessage, details = (string?)null }),
                Encoding.UTF8,
                "application/json")
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Admin"));

        var exception = await Assert.ThrowsAnyAsync<Exception>(() =>
            service.SetMemberRoleAsync(MemberId, ProfileRole.Member));

        Assert.IsType(expectedException, exception);
        Assert.Equal(expectedMessage, exception.Message);
    }

    [Fact]
    public async Task SynchronizeSanctionStatus_IsNotSupportedAndSendsNoRequest()
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            calls++;
            return JsonResponse("[]");
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Admin"));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            service.SynchronizeSanctionStatusAsync(MemberId, hasActiveSanction: true));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task GetCurrentProfile_ReadsOnlyTheSignedInProfileForAnyRole()
    {
        string? query = null;
        using var httpClient = CreateHttpClient(request =>
        {
            query = DecodeQuery(request.RequestUri!.Query);
            return JsonResponse($"[{ProfileJson(CurrentUserId, "Test User", "member", "active")}]");
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Member"));

        var profile = await service.GetCurrentProfileAsync();

        Assert.Equal(CurrentUserId, profile.Id);
        Assert.Contains($"id=eq.{CurrentUserId:D}", query);
    }

    [Fact]
    public async Task CreateMember_SignsUpWithPublicKeyOnlyAndReturnsTheNewProfile()
    {
        var requests = new List<(HttpRequestMessage Request, string? Body)>();
        using var httpClient = CreateHttpClient(async request =>
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync();
            requests.Add((request, body));
            return request.RequestUri!.AbsolutePath == "/auth/v1/signup"
                ? JsonResponse($$"""{"id":"{{MemberId}}","email":"new@example.org","identities":[{"id":"x"}]}""")
                : JsonResponse($"[{ProfileJson(MemberId, "New Member", "member", "active", email: "new@example.org")}]");
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Librarian"));

        var created = await service.CreateMemberAsync(
            new NewMemberRequest("  New Member ", " New@Example.org ", "secret123"));

        Assert.Equal(MemberId, created.Id);
        Assert.Equal(ProfileRole.Member, created.Role);
        Assert.Equal(2, requests.Count);

        var (signUp, signUpBody) = requests[0];
        Assert.Equal(HttpMethod.Post, signUp.Method);
        Assert.Equal("sb_publishable_fake", signUp.Headers.GetValues("apikey").Single());
        Assert.Null(signUp.Headers.Authorization);
        using var json = JsonDocument.Parse(signUpBody!);
        Assert.Equal("new@example.org", json.RootElement.GetProperty("email").GetString());
        Assert.Equal("secret123", json.RootElement.GetProperty("password").GetString());
        Assert.Equal("New Member", json.RootElement.GetProperty("data").GetProperty("full_name").GetString());

        AssertAuthenticated(requests[1].Request);
        Assert.Contains($"id=eq.{MemberId:D}", DecodeQuery(requests[1].Request.RequestUri!.Query));
    }

    [Fact]
    public async Task CreateMember_ReadsUserIdFromAutoConfirmedSession()
    {
        using var httpClient = CreateHttpClient(request =>
            request.RequestUri!.AbsolutePath == "/auth/v1/signup"
                ? JsonResponse($$$"""{"access_token":"t","refresh_token":"r","user":{"id":"{{{MemberId}}}","identities":[{"id":"x"}]}}""")
                : JsonResponse($"[{ProfileJson(MemberId, "New Member", "member", "active")}]"));
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Admin"));

        var created = await service.CreateMemberAsync(new NewMemberRequest("New Member", "new@example.org", "secret123"));

        Assert.Equal(MemberId, created.Id);
    }

    [Fact]
    public async Task CreateMember_ObfuscatedUserMeansTheEmailIsAlreadyRegistered()
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            calls++;
            return JsonResponse($$"""{"id":"{{MemberId}}","identities":[]}""");
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Librarian"));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateMemberAsync(new NewMemberRequest("Ana", "ana@example.org", "secret123")));

        Assert.Contains("already be registered", exception.Message);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData("user_already_exists", "already exists")]
    [InlineData("weak_password", "too weak")]
    [InlineData("signup_disabled", "disabled")]
    public async Task CreateMember_MapsSupabaseAuthErrors(string errorCode, string expectedMessage)
    {
        using var httpClient = CreateHttpClient(_ => new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
        {
            Content = new StringContent(
                $$"""{"code":422,"error_code":"{{errorCode}}","msg":"raw"}""",
                Encoding.UTF8,
                "application/json")
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Librarian"));

        var exception = await Assert.ThrowsAsync<SupabaseDataException>(() =>
            service.CreateMemberAsync(new NewMemberRequest("Ana", "ana@example.org", "secret123")));

        Assert.Contains(expectedMessage, exception.Message);
        Assert.Equal(errorCode, exception.ErrorCode);
    }

    [Fact]
    public async Task CreateMember_IsRejectedForMembersWithoutSendingRequests()
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            calls++;
            return JsonResponse("[]");
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Member"));

        Assert.False(service.CanCreateMembers);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.CreateMemberAsync(new NewMemberRequest("Ana", "ana@example.org", "secret123")));
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData("", "ana@example.org", "secret123")]
    [InlineData("Ana", "not-an-email", "secret123")]
    [InlineData("Ana", "ana@example.org", "123")]
    public async Task CreateMember_ValidatesInputBeforeSendingRequests(string name, string email, string password)
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            calls++;
            return JsonResponse("[]");
        });
        var service = new SupabaseMemberService(CreateDataClient(httpClient), Session("Admin"));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateMemberAsync(new NewMemberRequest(name, email, password)));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task MemberEditor_ReportsMismatchedPasswordsWithoutCallingTheService()
    {
        var service = new MockMemberService(Session("Librarian"));
        var viewModel = new MemberEditorViewModel(service)
        {
            FullName = "Ana",
            Email = "ana.new@example.org",
            Password = "secret123",
            ConfirmPassword = "secret124"
        };
        var closed = false;
        viewModel.RequestClose += _ => closed = true;

        await viewModel.SaveAsync();

        Assert.Equal("The passwords do not match.", viewModel.ErrorMessage);
        Assert.False(closed);
        Assert.Null(viewModel.CreatedMember);
    }

    [Fact]
    public async Task MemberEditor_CreatesMemberAndClosesWithSuccess()
    {
        var service = new MockMemberService(Session("Librarian"));
        var viewModel = new MemberEditorViewModel(service)
        {
            FullName = " Nueva Socia ",
            Email = "nueva.socia@example.org",
            Password = "secret123",
            ConfirmPassword = "secret123"
        };
        bool? closedWith = null;
        viewModel.RequestClose += saved => closedWith = saved;

        await viewModel.SaveAsync();

        Assert.True(closedWith);
        Assert.NotNull(viewModel.CreatedMember);
        Assert.Equal("Nueva Socia", viewModel.CreatedMember!.FullName);
        Assert.Equal(ProfileRole.Member, viewModel.CreatedMember.Role);
        Assert.NotNull(await service.GetMemberByIdAsync(viewModel.CreatedMember.Id));
    }

    [Fact]
    public async Task MockMemberService_RejectsDuplicateEmails()
    {
        var service = new MockMemberService(Session("Admin"));
        await service.CreateMemberAsync(new NewMemberRequest("Ana", "dup@example.org", "secret123"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateMemberAsync(new NewMemberRequest("Other", "DUP@example.org", "secret123")));
    }

    [Fact]
    public async Task Settings_DisplaysTheAuthenticatedUsersDatabaseProfile()
    {
        using var httpClient = CreateHttpClient(_ =>
            JsonResponse($"[{ProfileJson(CurrentUserId, "Database Name", "admin", "active", email: "db@example.org")}]"));
        var session = Session("Admin");
        var viewModel = CreateSettingsViewModel(
            new SupabaseMemberService(CreateDataClient(httpClient), session),
            session,
            new RecordingErrorReporter());

        await viewModel.InitializeAsync();

        Assert.Equal("Database Name", viewModel.ProfileFullName);
        Assert.Equal("db@example.org", viewModel.ProfileEmail);
        Assert.Equal("Admin", viewModel.ProfileRole);
        Assert.Equal("Active", viewModel.ProfileStatus);
        Assert.Equal("March 4, 2026", viewModel.ProfileMemberSince);
        Assert.False(viewModel.HasProfileError);
        Assert.False(viewModel.IsProfileLoading);
    }

    [Fact]
    public async Task Settings_FallsBackToSessionDataWhenProfileCannotBeLoaded()
    {
        using var httpClient = CreateHttpClient(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        });
        var session = Session("Librarian");
        var reporter = new RecordingErrorReporter();
        var viewModel = CreateSettingsViewModel(
            new SupabaseMemberService(CreateDataClient(httpClient), session),
            session,
            reporter);

        await viewModel.InitializeAsync();

        Assert.Equal("Test User", viewModel.ProfileFullName);
        Assert.Equal("Librarian", viewModel.ProfileRole);
        Assert.Equal("Unavailable", viewModel.ProfileStatus);
        Assert.True(viewModel.HasProfileError);
        Assert.True(reporter.Called);
    }

    [Fact]
    public void SupabaseComposition_UsesRealMembersOnlyForMembersAndSettings()
    {
        using var provider = CompositionRoot.BuildForSupabase(
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_fake"));

        Assert.IsType<MockMemberService>(provider.GetRequiredService<IMemberService>());
        Assert.NotNull(provider.GetRequiredService<SupabaseMemberService>());
        Assert.IsType<MockLoanService>(provider.GetRequiredService<ILoanService>());
        Assert.IsType<MockSanctionService>(provider.GetRequiredService<ISanctionService>());
    }

    private static SettingsViewModel CreateSettingsViewModel(
        IMemberService memberService,
        IUserSessionService session,
        IUserFacingErrorReporter reporter) =>
        new(
            new InMemoryPreferencesService(),
            session,
            new MockNavigationCatalogService(),
            reporter,
            memberService);

    private static string ProfileJson(
        Guid id,
        string name,
        string role,
        string status,
        string email = "ana@example.org") =>
        JsonSerializer.Serialize(new
        {
            id,
            full_name = name,
            email,
            role,
            status,
            created_at = "2026-03-04T12:00:00Z"
        });

    private static IUserSessionService Session(string role, ProfileStatus status = ProfileStatus.Active)
    {
        if (status == ProfileStatus.Active)
        {
            var session = new AuthenticatedUserSessionService();
            session.SetAuthenticatedUser(new UserSession
            {
                UserId = CurrentUserId,
                FullName = "Test User",
                RoleLabel = role,
                Email = "test@example.com",
                Initials = "TU",
                Status = status
            });
            return session;
        }

        return new StaticSession(new UserSession
        {
            UserId = CurrentUserId,
            FullName = "Test User",
            RoleLabel = role,
            Email = "test@example.com",
            Initials = "TU",
            Status = status
        });
    }

    private static SupabaseDataRestClient CreateDataClient(HttpClient httpClient) =>
        new(
            httpClient,
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_fake"),
            new TestAuthenticationService());

    private static HttpClient CreateHttpClient(Func<HttpRequestMessage, HttpResponseMessage> handler) =>
        new(new CallbackHttpMessageHandler(request => Task.FromResult(handler(request))));

    private static HttpClient CreateHttpClient(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) =>
        new(new CallbackHttpMessageHandler(handler));

    private static void AssertAuthenticated(HttpRequestMessage request)
    {
        Assert.Equal("sb_publishable_fake", request.Headers.GetValues("apikey").Single());
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal("test-access-token", request.Headers.Authorization?.Parameter);
    }

    private static HttpResponseMessage Page(string json, string contentRange)
    {
        var response = JsonResponse(json);
        response.Content.Headers.TryAddWithoutValidation("Content-Range", contentRange);
        return response;
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static string DecodeQuery(string query) =>
        Uri.UnescapeDataString(query.TrimStart('?'));

    private sealed class StaticSession(UserSession session) : IUserSessionService
    {
        public UserSession GetCurrentOperator() => session;
    }

    private sealed class InMemoryPreferencesService : IApplicationPreferencesService
    {
        public Task<ApplicationPreferences> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApplicationPreferences.Default);

        public Task SaveAsync(ApplicationPreferences preferences, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class RecordingErrorReporter : IUserFacingErrorReporter
    {
        public bool Called { get; private set; }
        public void Report(Exception exception, string? userMessage = null) => Called = true;
    }

    private sealed class TestAuthenticationService : IAuthenticationService
    {
        public Task<AuthenticationResult> RestoreSessionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(AuthenticationResult.Failure());

        public Task<AuthenticationResult> SignInAsync(
            string email,
            string password,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AuthenticationResult.Failure());

        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult("test-access-token");

        public Task SignOutAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class CallbackHttpMessageHandler(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            handler(request);
    }
}
