using System.Net;
using System.Net.Http;
using System.Text;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.Services.Mock;
using BiblioFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class OverdueLoanBadgeTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SupabaseLoanService_CountsStoredAndDerivedOverdueLoansWithOneRowAtMost()
    {
        string? query = null;
        using var httpClient = new HttpClient(new CallbackHandler(request =>
        {
            query = Uri.UnescapeDataString(request.RequestUri!.Query.TrimStart('?'));
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json")
            };
            response.Content.Headers.TryAddWithoutValidation("Content-Range", "*/7");
            return response;
        }));
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Session("Librarian"), new FixedTime(Now));

        var count = await service.GetOverdueLoanCountAsync();

        Assert.Equal(7, count);
        Assert.Contains("select=id", query);
        Assert.Contains("or=(status.eq.overdue,and(status.eq.active,due_date.lt.\"2026-06-01T12:00:00.000Z\"))", query);
        Assert.Contains("limit=1", query);
    }

    [Fact]
    public async Task SupabaseLoanService_OverdueCountIsStaffOnly()
    {
        var calls = 0;
        using var httpClient = new HttpClient(new CallbackHandler(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Session("Member"), new FixedTime(Now));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetOverdueLoanCountAsync());
        Assert.Equal(0, calls);
    }

    [Fact]
    public void LiveCount_ReplacesTheMockBadgeWithoutChangingSharedCatalogItems()
    {
        using var provider = CompositionRoot.Build();

        var main = CreateMainWindow(provider, new FakeOverdueCount());

        Assert.Null(LoansItem(main).BadgeText);
        Assert.Equal("23", provider.GetRequiredService<INavigationCatalogService>()
            .GetNavigationItems().Single(item => item.Section == NavigationSection.Loans).BadgeText);
    }

    [Fact]
    public async Task Refresh_ShowsTheCountAndHidesTheBadgeAtZero()
    {
        using var provider = CompositionRoot.Build();
        var counts = new FakeOverdueCount(4, 0, 1234);
        var main = CreateMainWindow(provider, counts);

        await main.RefreshOverdueLoanBadgeAsync();
        Assert.Equal("4", LoansItem(main).BadgeText);

        await main.RefreshOverdueLoanBadgeAsync();
        Assert.Null(LoansItem(main).BadgeText);

        await main.RefreshOverdueLoanBadgeAsync();
        Assert.Equal("1,234", LoansItem(main).BadgeText);
    }

    [Fact]
    public async Task RefreshFailures_KeepTheLastKnownValueWithoutThrowing()
    {
        using var provider = CompositionRoot.Build();
        var counts = new FakeOverdueCount(new InvalidOperationException("Network down"), 3, new HttpRequestException("Timeout"));
        var main = CreateMainWindow(provider, counts);

        await main.RefreshOverdueLoanBadgeAsync();
        Assert.Null(LoansItem(main).BadgeText);

        await main.RefreshOverdueLoanBadgeAsync();
        await main.RefreshOverdueLoanBadgeAsync();
        Assert.Equal("3", LoansItem(main).BadgeText);
    }

    [Fact]
    public async Task DashboardLoad_ReusesItsOverdueFigureWithoutAnotherRequest()
    {
        using var provider = CompositionRoot.Build();
        var counts = new FakeOverdueCount(99);
        var main = CreateMainWindow(provider, counts);

        await provider.GetRequiredService<DashboardViewModel>().LoadAsync();

        Assert.Equal("23", LoansItem(main).BadgeText);
        Assert.Equal(0, counts.Calls);

        // The dashboard figure is fresh, so navigating to Loans or Dashboard does not request it again.
        main.NavigateTo(NavigationSection.Loans);
        main.NavigateTo(NavigationSection.Dashboard);
        Assert.Equal(0, counts.Calls);
    }

    [Fact]
    public void NavigatingToLoansOrDashboard_LoadsTheCountWhenItIsNotKnown()
    {
        using var provider = CompositionRoot.Build();
        var counts = new FakeOverdueCount(5, 6);
        var main = CreateMainWindow(provider, counts);

        main.NavigateTo(NavigationSection.Catalog);
        Assert.Equal(0, counts.Calls);

        main.NavigateTo(NavigationSection.Loans);
        Assert.Equal(1, counts.Calls);
        Assert.Equal("5", LoansItem(main).BadgeText);

        main.NavigateTo(NavigationSection.Dashboard);
        Assert.Equal(1, counts.Calls);
    }

    [Fact]
    public async Task LoanReturnAndRenewal_RefreshTheBadge()
    {
        using var provider = CompositionRoot.Build();
        var counts = new FakeOverdueCount(2, 1);
        var main = CreateMainWindow(provider, counts);
        var loansViewModel = provider.GetRequiredService<LoansViewModel>();
        var loanService = provider.GetRequiredService<ILoanService>();
        var member = (await loanService.GetEligibleMembersAsync())[0];
        var copies = await loanService.GetAvailableCopiesAsync();
        var renewable = await loanService.CreateLoanAsync(member.Id, copies[0].Id);
        var returnable = await loanService.CreateLoanAsync(member.Id, copies[1].Id);

        await loansViewModel.RenewLoanAsync(await loanService.GetLoanByIdAsync(renewable.Id));
        Assert.Equal(1, counts.Calls);
        Assert.Equal("2", LoansItem(main).BadgeText);

        await loansViewModel.RegisterReturnAsync(await loanService.GetLoanByIdAsync(returnable.Id));
        Assert.Equal(2, counts.Calls);
        Assert.Equal("1", LoansItem(main).BadgeText);
    }

    [Fact]
    public void MockMode_KeepsTheOriginalLoansBadge()
    {
        using var provider = CompositionRoot.Build();

        var main = provider.GetRequiredService<MainWindowViewModel>();

        Assert.Equal("23", LoansItem(main).BadgeText);
    }

    [Fact]
    public void SupabaseComposition_ProvidesTheLiveOverdueCount()
    {
        using var provider = CompositionRoot.BuildForSupabase(
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_fake"));

        Assert.IsType<SupabaseLoanService>(provider.GetRequiredService<IOverdueLoanCountService>());
    }

    private static MainWindowViewModel CreateMainWindow(ServiceProvider provider, IOverdueLoanCountService counts) =>
        new(
            provider.GetRequiredService<IUserSessionService>(),
            provider.GetRequiredService<INavigationCatalogService>(),
            provider.GetRequiredService<DashboardViewModel>(),
            provider.GetRequiredService<CatalogViewModel>(),
            provider.GetRequiredService<CopiesViewModel>(),
            provider.GetRequiredService<MembersViewModel>(),
            provider.GetRequiredService<LoansViewModel>(),
            provider.GetRequiredService<ReservationsViewModel>(),
            provider.GetRequiredService<INavigationViewModelFactory>(),
            provider.GetRequiredService<ISearchStateService>(),
            provider.GetRequiredService<IApplicationPreferencesService>(),
            provider.GetRequiredService<ILogger<MainWindowViewModel>>(),
            counts);

    private static NavigationItem LoansItem(MainWindowViewModel main) =>
        main.NavigationItems.Single(item => item.Section == NavigationSection.Loans);

    private static IUserSessionService Session(string role)
    {
        var session = new AuthenticatedUserSessionService();
        session.SetAuthenticatedUser(new UserSession
        {
            UserId = Guid.Parse("2fbbd37f-0348-4f85-8fd5-173dcae4e63e"),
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

    /// <summary>Returns the queued results in order (an Exception entry is thrown); repeats the last one afterwards.</summary>
    private sealed class FakeOverdueCount(params object[] results) : IOverdueLoanCountService
    {
        public int Calls { get; private set; }

        public Task<int> GetOverdueLoanCountAsync(CancellationToken cancellationToken = default)
        {
            var result = results.Length == 0 ? 0 : results[Math.Min(Calls, results.Length - 1)];
            Calls++;
            return result is Exception exception
                ? Task.FromException<int>(exception)
                : Task.FromResult((int)result);
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestAuthenticationService : IAuthenticationService
    {
        public Task<AuthenticationResult> RestoreSessionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(AuthenticationResult.Failure());

        public Task<AuthenticationResult> SignInAsync(string email, string password, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuthenticationResult.Failure());

        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult("test-access-token");

        public Task SignOutAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class CallbackHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }
}
