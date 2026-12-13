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

public sealed class SupabaseSanctionTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.Parse("2fbbd37f-0348-4f85-8fd5-173dcae4e63e");
    private static readonly Guid MemberId = Guid.Parse("6b0e8f5c-5f3e-4f61-9a0c-1d2e3f4a5b6c");
    private static readonly Guid OtherMemberId = Guid.Parse("7b0e8f5c-5f3e-4f61-9a0c-1d2e3f4a5b6c");
    private static readonly Guid BookId = Guid.Parse("a39b4729-3e73-46dc-af1b-78dc45a9473b");
    private static readonly Guid CopyId = Guid.Parse("17577530-f178-4d21-906f-161276e35f69");
    private static readonly Guid LoanId = Guid.Parse("8f2f1171-5405-4074-a142-d6cbdde26a78");
    private static readonly Guid SanctionId = Guid.Parse("bf2f1171-5405-4074-a142-d6cbdde26a78");

    [Fact]
    public async Task Sanctions_ReadMemberAndLoanAndApplyFiltersSortingAndPaging()
    {
        HttpRequestMessage? captured = null;
        using var httpClient = CreateHttpClient(request =>
        {
            captured = request;
            return Page($"[{SanctionJson("active", Now.AddDays(-1), Now.AddDays(3))}]", "10-10/11");
        });
        var service = new SupabaseSanctionService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var result = await service.GetSanctionsAsync(new SanctionQuery
        {
            Status = SanctionStatus.Active,
            SortField = SanctionSortField.EndDate,
            SortDescending = true,
            Page = 2,
            PageSize = 10
        });

        Assert.Equal(HttpMethod.Get, captured!.Method);
        Assert.Equal("test-access-token", captured.Headers.Authorization?.Parameter);
        Assert.EndsWith("/rest/v1/sanctions", captured.RequestUri!.AbsolutePath, StringComparison.Ordinal);
        var query = DecodeQuery(captured.RequestUri.Query);
        Assert.Contains("select=id,user_id,loan_id,start_date,end_date,reason,status,created_at,updated_at,profiles(", query);
        Assert.Contains("loans(id,user_id,copy_id,loan_date,due_date,return_date,renewals_count,status,created_at,updated_at,copies(", query);
        Assert.Contains("status=eq.active", query);
        Assert.Contains("end_date=gt.2026-06-01T12:00:00.000Z", query);
        Assert.Contains("order=end_date.desc,id.asc", query);
        Assert.Contains("limit=10", query);
        Assert.Contains("offset=10", query);

        Assert.Equal(11, result.TotalCount);
        var item = Assert.Single(result.Items);
        Assert.Equal(SanctionId, item.Id);
        Assert.Equal(SanctionStatus.Active, item.Status);
        Assert.Equal("Late return: 4 day(s)", item.Reason);
        Assert.Equal("Ana Member", item.MemberName);
        Assert.Equal("Sanctioned", item.MemberStatusLabel);
        Assert.Equal("Clean Architecture", item.BookTitle);
        Assert.Equal("BF-0001-A", item.InventoryCode);
        Assert.Equal(LoanStatus.Returned, item.Loan.Status);
        Assert.Equal(Now.AddDays(3).ToLocalTime(), item.Sanction.EndDate);
    }

    [Fact]
    public async Task Sanctions_ActiveRowsPastTheirEndDateArePresentedAndFilteredAsExpired()
    {
        string? query = null;
        using var httpClient = CreateHttpClient(request =>
        {
            query = DecodeQuery(request.RequestUri!.Query);
            return Page($"[{SanctionJson("active", Now.AddDays(-5), Now.AddMinutes(-1))}]", "0-0/1");
        });
        var service = new SupabaseSanctionService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var result = await service.GetSanctionsAsync(new SanctionQuery { Status = SanctionStatus.Expired });

        Assert.Contains(
            "and=(or(status.eq.expired,and(status.eq.active,end_date.lte.\"2026-06-01T12:00:00.000Z\")))",
            query);
        Assert.Equal(SanctionStatus.Expired, Assert.Single(result.Items).Status);
    }

    [Fact]
    public async Task Sanctions_SearchResolvesMembersLoansReasonAndExactIds()
    {
        var requests = new List<(string Path, string Query)>();
        using var httpClient = CreateHttpClient(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = DecodeQuery(request.RequestUri.Query);
            requests.Add((path, query));
            if (path.EndsWith("/profiles", StringComparison.Ordinal))
                return JsonResponse($$"""[{"id":"{{MemberId}}"}]""");
            if (path.EndsWith("/copies", StringComparison.Ordinal))
                return JsonResponse($$"""[{"id":"{{CopyId}}"}]""");
            if (path.EndsWith("/books", StringComparison.Ordinal))
                return JsonResponse("[]");
            if (path.EndsWith("/loans", StringComparison.Ordinal))
                return JsonResponse($$"""[{"id":"{{LoanId}}"}]""");
            return Page("[]", "*/0");
        });
        var service = new SupabaseSanctionService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        await service.GetSanctionsAsync(new SanctionQuery { SearchText = LoanId.ToString() });

        Assert.Contains(requests, r => r.Path.EndsWith("/loans", StringComparison.Ordinal) &&
                                       r.Query.Contains($"copy_id=in.({CopyId:D})"));
        var sanctionsQuery = requests.Single(r => r.Path.EndsWith("/sanctions", StringComparison.Ordinal)).Query;
        Assert.Contains("and=(or(reason.ilike.", sanctionsQuery);
        Assert.Contains($"id.eq.{LoanId:D}", sanctionsQuery);
        Assert.Contains($"loan_id.eq.{LoanId:D}", sanctionsQuery);
        Assert.Contains($"user_id.in.({MemberId:D})", sanctionsQuery);
        Assert.Contains($"loan_id.in.({LoanId:D})", sanctionsQuery);
    }

    [Fact]
    public async Task Sanctions_StartDateRangeAndMemberSortAreSentToTheServer()
    {
        string? query = null;
        using var httpClient = CreateHttpClient(request =>
        {
            query = DecodeQuery(request.RequestUri!.Query);
            return Page("[]", "*/0");
        });
        var service = new SupabaseSanctionService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        await service.GetSanctionsAsync(new SanctionQuery
        {
            StartFrom = new DateTime(2026, 5, 1),
            StartThrough = new DateTime(2026, 5, 31),
            SortField = SanctionSortField.Member,
            SortDescending = false
        });

        var from = new DateTimeOffset(DateTime.SpecifyKind(new DateTime(2026, 5, 1), DateTimeKind.Local));
        var through = new DateTimeOffset(DateTime.SpecifyKind(new DateTime(2026, 6, 1), DateTimeKind.Local));
        Assert.Contains($"start_date.gte.\"{from.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss.fff'Z'}\"", query);
        Assert.Contains($"start_date.lt.\"{through.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss.fff'Z'}\"", query);
        Assert.Contains("order=profiles(full_name).asc,id.asc", query);
    }

    [Fact]
    public async Task Sanctions_RejectUnsupportedStatusAndMismatchedLoanMember()
    {
        var responses = new Queue<string>(
        [
            $"[{SanctionJson("revoked", Now.AddDays(-1), Now.AddDays(3))}]",
            $"[{SanctionJson("active", Now.AddDays(-1), Now.AddDays(3), loanUserId: OtherMemberId)}]"
        ]);
        using var httpClient = CreateHttpClient(_ => JsonResponse(responses.Dequeue()));
        var service = new SupabaseSanctionService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        await Assert.ThrowsAsync<SupabaseDataException>(() => service.GetSanctionByIdAsync(SanctionId));
        await Assert.ThrowsAsync<SupabaseDataException>(() => service.GetSanctionByIdAsync(SanctionId));
    }

    [Fact]
    public async Task Sanctions_RequireActiveStaffAndOnlyEverRead()
    {
        var methods = new List<HttpMethod>();
        using var httpClient = CreateHttpClient(request =>
        {
            methods.Add(request.Method);
            return JsonResponse($"[{SanctionJson("active", Now.AddDays(-1), Now.AddDays(3))}]");
        });
        var memberService = new SupabaseSanctionService(CreateDataClient(httpClient), Session("Member"), new FixedTime(Now));
        var staffService = new SupabaseSanctionService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => memberService.GetSanctionsAsync(new SanctionQuery()));
        Assert.Empty(methods);

        var sanction = await staffService.GetSanctionByIdAsync(SanctionId);

        Assert.NotNull(sanction);
        Assert.All(methods, method => Assert.Equal(HttpMethod.Get, method));
        Assert.Equal(
            new[] { nameof(ISanctionService.GetSanctionByIdAsync), nameof(ISanctionService.GetSanctionsAsync) },
            typeof(ISanctionService).GetMethods().Select(method => method.Name).Order().ToArray());
    }

    [Fact]
    public void SupabaseComposition_UsesRealSanctionsOnlyForTheSanctionsScreen()
    {
        using var provider = CompositionRoot.BuildForSupabase(
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_fake"));

        Assert.IsType<MockSanctionService>(provider.GetRequiredService<ISanctionService>());
        Assert.NotNull(provider.GetRequiredService<SupabaseSanctionService>());
        Assert.IsType<MockReportService>(provider.GetRequiredService<IReportService>());
    }

    [Fact]
    public void MockComposition_StillResolvesSanctionsViewModel()
    {
        using var provider = CompositionRoot.Build();

        Assert.NotNull(provider.GetRequiredService<SanctionsViewModel>());
        Assert.IsType<MockSanctionService>(provider.GetRequiredService<ISanctionService>());
    }

    private static string SanctionJson(
        string status,
        DateTimeOffset startDate,
        DateTimeOffset endDate,
        Guid? loanUserId = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = SanctionId,
            ["user_id"] = MemberId,
            ["loan_id"] = LoanId,
            ["start_date"] = startDate,
            ["end_date"] = endDate,
            ["reason"] = "Late return: 4 day(s)",
            ["status"] = status,
            ["created_at"] = startDate,
            ["updated_at"] = startDate,
            ["profiles"] = new
            {
                id = MemberId,
                full_name = "Ana Member",
                email = "ana@example.org",
                role = "member",
                status = "sanctioned",
                created_at = "2026-01-01T00:00:00Z"
            },
            ["loans"] = new Dictionary<string, object?>
            {
                ["id"] = LoanId,
                ["user_id"] = loanUserId ?? MemberId,
                ["copy_id"] = CopyId,
                ["loan_date"] = startDate.AddDays(-18),
                ["due_date"] = startDate.AddDays(-4),
                ["return_date"] = startDate,
                ["renewals_count"] = 0,
                ["status"] = "returned",
                ["created_at"] = startDate.AddDays(-18),
                ["updated_at"] = startDate,
                ["copies"] = new
                {
                    id = CopyId,
                    book_id = BookId,
                    inventory_code = "BF-0001-A",
                    location = "Main Floor",
                    status = "available",
                    created_at = "2026-01-01T00:00:00Z",
                    updated_at = "2026-01-02T00:00:00Z",
                    books = new { id = BookId, title = "Clean Architecture", isbn = "978-0-13-449416-6", authors = "Robert C. Martin" }
                }
            }
        });

    private static IUserSessionService Staff() => Session("Admin");

    private static IUserSessionService Session(string role)
    {
        var session = new AuthenticatedUserSessionService();
        session.SetAuthenticatedUser(new UserSession
        {
            UserId = UserId,
            FullName = "Test User",
            RoleLabel = role,
            Email = "test@example.com",
            Initials = "TU",
            Status = ProfileStatus.Active
        });
        return session;
    }

    private static SupabaseDataRestClient CreateDataClient(HttpClient httpClient) =>
        new(
            httpClient,
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_fake"),
            new TestAuthenticationService());

    private static HttpClient CreateHttpClient(Func<HttpRequestMessage, HttpResponseMessage> handler) =>
        new(new CallbackHttpMessageHandler(handler));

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

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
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
        Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }
}
