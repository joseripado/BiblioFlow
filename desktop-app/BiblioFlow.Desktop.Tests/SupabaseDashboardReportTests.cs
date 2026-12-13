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

public sealed class SupabaseDashboardReportTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.Parse("2fbbd37f-0348-4f85-8fd5-173dcae4e63e");
    private static readonly Guid MemberId = Guid.Parse("6b0e8f5c-5f3e-4f61-9a0c-1d2e3f4a5b6c");
    private static readonly Guid OtherMemberId = Guid.Parse("7b0e8f5c-5f3e-4f61-9a0c-1d2e3f4a5b6c");
    private static readonly Guid BookA = Guid.Parse("a39b4729-3e73-46dc-af1b-78dc45a9473b");
    private static readonly Guid BookB = Guid.Parse("b39b4729-3e73-46dc-af1b-78dc45a9473b");
    private static readonly Guid CopyId = Guid.Parse("17577530-f178-4d21-906f-161276e35f69");

    // ---------- Dashboard ----------

    [Fact]
    public async Task Dashboard_UsesExactLibraryWideCountsAndRealRecentLoans()
    {
        var paths = new List<string>();
        using var httpClient = CreateHttpClient(request => DashboardResponse(request, paths));
        var service = new SupabaseDashboardService(CreateDataClient(httpClient), Session("Librarian"), new FixedTime(Now));

        var data = await service.GetDashboardDataAsync();

        Assert.DoesNotContain(paths, path => path.Contains("/rpc/", StringComparison.Ordinal));
        var summary = data.Summary;
        Assert.Equal(120, summary.TotalBooks);
        Assert.Equal(3, summary.BooksAddedThisMonth);
        Assert.Equal(410, summary.TotalCopies);
        Assert.Equal(300, summary.AvailableCopies);
        Assert.Equal(4, summary.UnderRepairCopies);
        Assert.Equal(60, summary.ActiveLoans);
        Assert.Equal(5, summary.OverdueLoans);
        Assert.Equal(2, summary.LoansDueToday);
        Assert.Equal(6, summary.ReadyReservations);
        Assert.Equal(15, summary.PendingReservations);

        Assert.Empty(data.RecentActivities);
        Assert.Equal(SupabaseDashboardService.RecentActivityUnavailableMessage, data.RecentActivityUnavailableMessage);
        Assert.Collection(
            data.Notices,
            notice => Assert.Equal("5 overdue loans require follow-up", notice.Title),
            notice => Assert.Equal("1 ready reservation expires within 24 hours", notice.Title),
            notice => Assert.Equal("4 copies under repair", notice.Title));
        Assert.Collection(
            data.RecentLoans,
            loan =>
            {
                Assert.Equal(LoanVisualStatus.Overdue, loan.Status);
                Assert.Equal("Ana Member", loan.MemberName);
                Assert.Equal("BF-0001-A", loan.InventoryCode);
            },
            loan => Assert.Equal(LoanVisualStatus.DueSoon, loan.Status));
    }

    [Fact]
    public async Task DashboardViewModel_ShowsRealTrendsAndActivityLimitation()
    {
        using var httpClient = CreateHttpClient(request => DashboardResponse(request, []));
        var viewModel = new DashboardViewModel(
            new SupabaseDashboardService(CreateDataClient(httpClient), Session("Admin"), new FixedTime(Now)),
            new SilentErrorReporter());

        await viewModel.LoadAsync();

        Assert.Equal("+3 this month", viewModel.KpiCards.Single(card => card.Title == "Total Books").TrendText);
        Assert.Equal("4 in repair", viewModel.KpiCards.Single(card => card.Title == "Total Copies").TrendText);
        Assert.Equal("2 due today", viewModel.KpiCards.Single(card => card.Title == "Active Loans").TrendText);
        Assert.True(viewModel.HasRecentActivityMessage);
        Assert.Empty(viewModel.RecentActivities);
        Assert.False(viewModel.HasStatusMessage);
    }

    [Fact]
    public async Task Dashboard_IsStaffOnlyAndExplainsItWithoutRequests()
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            calls++;
            return Page("[]", "*/0");
        });
        var service = new SupabaseDashboardService(CreateDataClient(httpClient), Session("Member"), new FixedTime(Now));
        var viewModel = new DashboardViewModel(service, new SilentErrorReporter());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetDashboardDataAsync());
        await viewModel.LoadAsync();

        Assert.Equal(0, calls);
        Assert.True(viewModel.HasStatusMessage);
        Assert.Contains("librarians and administrators", viewModel.StatusMessage);
    }

    // ---------- Reports ----------

    [Fact]
    public async Task CirculationReport_AppliesServerFiltersAndAggregatesByTitle()
    {
        string? query = null;
        using var httpClient = CreateHttpClient(request =>
        {
            query = DecodeQuery(request.RequestUri!.Query);
            Assert.EndsWith("/rest/v1/loans", request.RequestUri.AbsolutePath, StringComparison.Ordinal);
            return Page(
                $"[{CirculationJson(BookA, "Clean Architecture", "active", Now.AddDays(-20), Now.AddDays(-6))}," +
                $"{CirculationJson(BookA, "Clean Architecture", "returned", Now.AddDays(-40), Now.AddDays(-26))}," +
                $"{CirculationJson(BookB, "Data Systems", "active", Now.AddDays(-2), Now.AddDays(12))}]",
                "0-2/3");
        });
        var service = CreateReportService(httpClient);

        var result = await service.GetReportAsync(new ReportQuery
        {
            Type = ReportType.Circulation,
            FromDate = new DateTime(2026, 5, 1),
            ThroughDate = new DateTime(2026, 6, 15),
            SortField = ReportSortField.PrimaryValue,
            SortDescending = true
        });

        Assert.Contains("select=id,loan_date,due_date,status,copies(book_id,books(id,title,isbn))", query);
        Assert.Contains("loan_date.gte.", query);
        Assert.Contains("loan_date.lt.", query);
        Assert.Contains("limit=1000", query);
        Assert.Contains("order=id.asc", query);
        Assert.Equal(new[] { 3, 1, 1, 1 }, result.Metrics.Select(metric => metric.Value).ToArray());
        Assert.Equal(2, result.TotalCount);
        var first = result.Items[0];
        Assert.Equal("Clean Architecture", first.Name);
        Assert.Equal(2, first.PrimaryValue);
        Assert.Equal(1, first.SecondaryValue);
        Assert.Equal("0 active · 1 overdue · 1 returned", first.Status);
    }

    [Fact]
    public async Task Reports_ReadAllPagesOfTheFilteredSource()
    {
        var offsets = new List<string>();
        using var httpClient = CreateHttpClient(request =>
        {
            var query = DecodeQuery(request.RequestUri!.Query);
            offsets.Add(query.Split('&').Single(part => part.StartsWith("offset=", StringComparison.Ordinal)));
            var rows = query.Contains("offset=0", StringComparison.Ordinal)
                ? Enumerable.Repeat(CirculationJson(BookA, "Clean Architecture", "returned", Now.AddDays(-30), Now.AddDays(-16)), 1000)
                : [CirculationJson(BookB, "Data Systems", "returned", Now.AddDays(-30), Now.AddDays(-16))];
            return Page($"[{string.Join(",", rows)}]", "0-999/1001");
        });

        var result = await CreateReportService(httpClient).GetReportAsync(new ReportQuery { Type = ReportType.Circulation });

        Assert.Equal(new[] { "offset=0", "offset=1000" }, offsets.ToArray());
        Assert.Equal(1001, result.Metrics[0].Value);
        Assert.Equal(1000, result.Items.Single(row => row.Id == BookA).PrimaryValue);
    }

    [Fact]
    public async Task Reports_RejectSourcesAboveTheRecordLimitInsteadOfTruncating()
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            calls++;
            return Page("[]", "0-999/10001");
        });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateReportService(httpClient).GetReportAsync(new ReportQuery { Type = ReportType.Sanctions }));

        Assert.Equal(SupabaseReportService.TooManyRecordsMessage, exception.Message);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ReportsViewModel_ShowsTheRecordLimitMessage()
    {
        using var httpClient = CreateHttpClient(_ => Page("[]", "0-999/20000"));
        var viewModel = new ReportsViewModel(CreateReportService(httpClient), new SearchStateService(), new SilentErrorReporter());

        await viewModel.InitializeAsync();

        Assert.Equal(SupabaseReportService.TooManyRecordsMessage, viewModel.FeedbackMessage);
    }

    [Fact]
    public async Task InventoryReport_FiltersCopyStatusOnServerAndKeepsTitlesWithoutCopies()
    {
        string? copiesQuery = null;
        using var httpClient = CreateHttpClient(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/books", StringComparison.Ordinal))
            {
                return Page(
                    $$$"""[{"id":"{{{BookA}}}","title":"Clean Architecture","authors":"R. Martin","isbn":"111","category":{"name":"Software"}},{"id":"{{{BookB}}}","title":"Data Systems","authors":"A. Author","isbn":"222","category":null}]""",
                    "0-1/2");
            }

            copiesQuery = DecodeQuery(request.RequestUri.Query);
            return Page(
                $$"""[{"id":"{{CopyId}}","book_id":"{{BookA}}","inventory_code":"BF-0001-A","location":"Main","status":"available"},{"id":"{{Guid.NewGuid()}}","book_id":"{{BookA}}","inventory_code":"BF-0001-B","location":"Main","status":"under_repair"}]""",
                "0-1/2");
        });
        var service = CreateReportService(httpClient);

        var all = await service.GetReportAsync(new ReportQuery { Type = ReportType.Inventory, SortField = ReportSortField.Name, SortDescending = false });
        var repair = await service.GetReportAsync(new ReportQuery { Type = ReportType.Inventory, FilterValue = nameof(CopyStatus.UnderRepair) });

        Assert.Equal(2, all.TotalCount);
        Assert.Equal("Software · ISBN 111", all.Items[0].Details);
        Assert.Equal(0, all.Items[1].PrimaryValue);
        Assert.Equal("Uncategorized · ISBN 222", all.Items[1].Details);
        Assert.Contains("status=eq.under_repair", copiesQuery);
        Assert.Equal(1, repair.TotalCount);
    }

    [Fact]
    public async Task ReservationReport_PresentsLapsedReadyReservationsAsExpiredAndResolvesSearch()
    {
        var requests = new List<(string Path, string Query)>();
        using var httpClient = CreateHttpClient(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = DecodeQuery(request.RequestUri.Query);
            requests.Add((path, query));
            if (path.EndsWith("/profiles", StringComparison.Ordinal))
                return JsonResponse($$"""[{"id":"{{MemberId}}"}]""");
            if (path.EndsWith("/books", StringComparison.Ordinal))
                return JsonResponse($$"""[{"id":"{{BookA}}"}]""");
            if (path.EndsWith("/copies", StringComparison.Ordinal))
                return JsonResponse("[]");

            return Page(
                $"[{ReservationJson("ready_for_pickup", Now.AddHours(-2))},{ReservationJson("pending", null)}]",
                "0-1/2");
        });

        var result = await CreateReportService(httpClient).GetReportAsync(new ReportQuery
        {
            Type = ReportType.Reservations,
            SearchText = "clean"
        });

        var reservationQuery = requests.Single(r => r.Path.EndsWith("/reservations", StringComparison.Ordinal)).Query;
        Assert.Contains($"and=(or(user_id.in.({MemberId:D}),book_id.in.({BookA:D})))", reservationQuery);
        Assert.Equal(new[] { 2, 1, 0, 0, 1, 0 }, result.Metrics.Select(metric => metric.Value).ToArray());
        Assert.Equal(1, Assert.Single(result.Items).SecondaryValue);
    }

    [Fact]
    public async Task SanctionReport_ComputesPenaltyDaysAndSearchesReasonAndLoans()
    {
        string? sanctionQuery = null;
        using var httpClient = CreateHttpClient(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/copies", StringComparison.Ordinal))
                return JsonResponse($$"""[{"id":"{{CopyId}}"}]""");
            if (path.EndsWith("/loans", StringComparison.Ordinal))
                return JsonResponse($$"""[{"id":"{{BookB}}"}]""");
            if (!path.EndsWith("/sanctions", StringComparison.Ordinal))
                return JsonResponse("[]");

            sanctionQuery = DecodeQuery(request.RequestUri.Query);
            return Page($"[{SanctionJson("active", Now.AddDays(-2), Now.AddDays(2))},{SanctionJson("active", Now.AddDays(-9), Now.AddDays(-1))}]", "0-1/2");
        });

        var result = await CreateReportService(httpClient).GetReportAsync(new ReportQuery
        {
            Type = ReportType.Sanctions,
            SearchText = "BF-0001",
            SortField = ReportSortField.SecondaryValue
        });

        Assert.Contains("reason.ilike.\"*BF-0001*\"", sanctionQuery);
        Assert.Contains($"loan_id.in.({BookB:D})", sanctionQuery);
        Assert.Equal(new[] { 2, 1, 1, 0 }, result.Metrics.Select(metric => metric.Value).ToArray());
        Assert.Equal(8, result.Items[0].SecondaryValue);
        Assert.Equal("Expired", result.Items[0].Status);
        Assert.Equal("Late return: 4 day(s) · Clean Architecture · BF-0001-A", result.Items[0].Details);
    }

    [Fact]
    public async Task MemberReport_FiltersRoleOnServerAndCountsLoansForListedMembers()
    {
        string? loansQuery = null;
        string? profilesQuery = null;
        using var httpClient = CreateHttpClient(request =>
        {
            var query = DecodeQuery(request.RequestUri!.Query);
            if (request.RequestUri.AbsolutePath.EndsWith("/profiles", StringComparison.Ordinal))
            {
                profilesQuery = query;
                return Page(
                    $"[{ProfileJson(MemberId, "Ana Member", "librarian")},{ProfileJson(OtherMemberId, "Bob Staff", "librarian")}]",
                    "0-1/2");
            }

            loansQuery = query;
            return Page(
                $$"""[{"id":"{{Guid.NewGuid()}}","user_id":"{{MemberId}}","status":"returned"},{"id":"{{Guid.NewGuid()}}","user_id":"{{MemberId}}","status":"overdue"}]""",
                "0-1/2");
        });

        var result = await CreateReportService(httpClient).GetReportAsync(new ReportQuery
        {
            Type = ReportType.Members,
            FilterValue = $"role:{ProfileRole.Librarian}",
            SearchText = "a"
        });

        Assert.Contains("role=eq.librarian", profilesQuery);
        Assert.Contains("and=(or(full_name.ilike.\"*a*\",email.ilike.\"*a*\"))", profilesQuery);
        Assert.Contains($"user_id=in.({MemberId:D},{OtherMemberId:D})", loansQuery);
        var ana = result.Items.Single(row => row.Id == MemberId);
        Assert.Equal(2, ana.PrimaryValue);
        Assert.Equal(1, ana.SecondaryValue);
        Assert.Equal(0, result.Items.Single(row => row.Id == OtherMemberId).PrimaryValue);
    }

    [Fact]
    public async Task Reports_AreStaffOnly()
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            calls++;
            return Page("[]", "*/0");
        });
        var service = new SupabaseReportService(CreateDataClient(httpClient), Session("Member"), new FixedTime(Now));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetReportAsync(new ReportQuery()));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void SupabaseComposition_ResolvesDashboardAndReportServices()
    {
        using var provider = CompositionRoot.BuildForSupabase(
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_fake"));

        Assert.NotNull(provider.GetRequiredService<SupabaseDashboardService>());
        Assert.NotNull(provider.GetRequiredService<SupabaseReportService>());
        Assert.IsType<MockDashboardService>(provider.GetRequiredService<IDashboardService>());
    }

    // ---------- Helpers ----------

    private static HttpResponseMessage DashboardResponse(HttpRequestMessage request, List<string> paths)
    {
        var path = request.RequestUri!.AbsolutePath;
        var query = DecodeQuery(request.RequestUri.Query);
        paths.Add(path);
        AssertAuthenticated(request);

        if (path.EndsWith("/loans", StringComparison.Ordinal) && query.Contains("limit=8", StringComparison.Ordinal))
        {
            return JsonResponse(
                $"[{LoanJson("active", Now.AddDays(-20), Now.AddDays(-6))},{LoanJson("active", Now.AddDays(-12), Now.AddDays(2))}]");
        }

        var total = path switch
        {
            _ when path.EndsWith("/books", StringComparison.Ordinal) => query.Contains("created_at=gte.") ? 3 : 120,
            _ when path.EndsWith("/copies", StringComparison.Ordinal) =>
                query.Contains("status=eq.available") ? 300 : query.Contains("status=eq.under_repair") ? 4 : 410,
            _ when path.EndsWith("/loans", StringComparison.Ordinal) =>
                query.Contains("due_date.gte.") ? 2 : query.Contains("or=(status.eq.overdue") ? 5 : 60,
            _ when path.EndsWith("/reservations", StringComparison.Ordinal) =>
                query.Contains("pickup_deadline.lte.") ? 1 : query.Contains("pickup_deadline=gt.") ? 6 : 9,
            _ => throw new InvalidOperationException($"Unexpected request {path}")
        };
        Assert.Contains("limit=1", query);
        return Page("[]", $"*/{total}");
    }

    private static string LoanJson(string status, DateTimeOffset loanDate, DateTimeOffset dueDate) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = Guid.NewGuid(),
            ["user_id"] = MemberId,
            ["copy_id"] = CopyId,
            ["loan_date"] = loanDate,
            ["due_date"] = dueDate,
            ["return_date"] = null,
            ["renewals_count"] = 0,
            ["status"] = status,
            ["created_at"] = loanDate,
            ["updated_at"] = loanDate,
            ["profiles"] = new
            {
                id = MemberId,
                full_name = "Ana Member",
                email = "ana@example.org",
                role = "member",
                status = "active",
                created_at = "2026-01-01T00:00:00Z"
            },
            ["copies"] = new
            {
                id = CopyId,
                book_id = BookA,
                inventory_code = "BF-0001-A",
                location = "Main Floor",
                status = "on_loan",
                created_at = "2026-01-01T00:00:00Z",
                updated_at = "2026-01-02T00:00:00Z",
                books = new { id = BookA, title = "Clean Architecture", isbn = "111", authors = "R. Martin" }
            }
        });

    private static string CirculationJson(Guid bookId, string title, string status, DateTimeOffset loanDate, DateTimeOffset dueDate) =>
        JsonSerializer.Serialize(new
        {
            id = Guid.NewGuid(),
            loan_date = loanDate,
            due_date = dueDate,
            status,
            copies = new { book_id = bookId, books = new { id = bookId, title, isbn = "111" } }
        });

    private static string ReservationJson(string status, DateTimeOffset? pickupDeadline) =>
        JsonSerializer.Serialize(new
        {
            id = Guid.NewGuid(),
            book_id = BookA,
            requested_at = Now.AddDays(-4),
            pickup_deadline = pickupDeadline,
            status,
            books = new { id = BookA, title = "Clean Architecture", isbn = "111" }
        });

    private static string SanctionJson(string status, DateTimeOffset start, DateTimeOffset end) =>
        JsonSerializer.Serialize(new
        {
            id = Guid.NewGuid(),
            start_date = start,
            end_date = end,
            reason = "Late return: 4 day(s)",
            status,
            profiles = new { full_name = "Ana Member", email = "ana@example.org" },
            loans = new { copies = new { inventory_code = "BF-0001-A", books = new { title = "Clean Architecture" } } }
        });

    private static string ProfileJson(Guid id, string name, string role) =>
        JsonSerializer.Serialize(new
        {
            id,
            full_name = name,
            email = "staff@example.org",
            role,
            status = "active",
            created_at = "2026-01-01T00:00:00Z"
        });

    private static SupabaseReportService CreateReportService(HttpClient httpClient) =>
        new(CreateDataClient(httpClient), Session("Admin"), new FixedTime(Now));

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

    private static void AssertAuthenticated(HttpRequestMessage request)
    {
        Assert.Equal("sb_publishable_fake", request.Headers.GetValues("apikey").Single());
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

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class SilentErrorReporter : IUserFacingErrorReporter
    {
        public void Report(Exception exception, string? userMessage = null)
        {
        }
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
        private readonly object _gate = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            // Dashboard and report requests run concurrently; keep test handlers single-threaded.
            lock (_gate)
                return Task.FromResult(handler(request));
        }
    }
}
