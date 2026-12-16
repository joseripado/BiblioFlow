using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class SupabaseCatalogCopyTests
{
    private static readonly Guid BookOneId = Guid.Parse("a39b4729-3e73-46dc-af1b-78dc45a9473b");
    private static readonly Guid BookTwoId = Guid.Parse("3205ff4d-6d3e-41a6-aadb-2cab9d025e0d");
    private static readonly Guid CopyId = Guid.Parse("17577530-f178-4d21-906f-161276e35f69");
    private static readonly Guid CategoryId = Guid.Parse("8f2f1171-5405-4074-a142-d6cbdde26a78");

    [Fact]
    public async Task BookService_LoadsCategoriesFromTheCategoriesTable()
    {
        using var httpClient = CreateHttpClient(request =>
        {
            AssertAuthenticated(request);
            Assert.EndsWith("/categories", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
            var query = DecodeQuery(request.RequestUri.Query);
            Assert.Contains("select=id,name", query);
            Assert.Contains("order=name.asc,id.asc", query);
            Assert.Contains("limit=1000", query);
            return Page(
                $$$"""[{"id":"{{{CategoryId}}}","name":"Literature"}]""",
                "0-0/1");
        });
        var service = new SupabaseBookService(CreateDataClient(httpClient), AdminUser());

        var categories = await service.GetCategoriesAsync();

        var category = Assert.Single(categories);
        Assert.Equal(CategoryId, category.Id);
        Assert.Equal("Literature", category.Name);
    }

    [Fact]
    public async Task BookService_PaginatesSearchAndDerivesStaffCountsFromCopies()
    {
        using var httpClient = CreateHttpClient(request =>
        {
            AssertAuthenticated(request);
            var query = DecodeQuery(request.RequestUri!.Query);
            if (request.RequestUri.AbsolutePath.EndsWith("/books", StringComparison.Ordinal))
            {
                Assert.Contains("or=", query);
                Assert.Contains("category_id=eq." + CategoryId.ToString("D"), query);
                Assert.Contains("limit=2", query);
                Assert.Contains("offset=0", query);
                Assert.Contains("order=title.asc,id.asc", query);
                Assert.Contains("%26", request.RequestUri.Query, StringComparison.OrdinalIgnoreCase);
                return Page(
                    $$$"""[{"id":"{{{BookOneId}}}","title":"Clean Architecture","authors":"Robert C. Martin","isbn":"978-0-13-449416-6","publisher":"Prentice Hall","publication_year":2017,"category_id":"{{{CategoryId}}}","language":"en","description":null,"created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","category":{"name":"Software Engineering"}},{"id":"{{{BookTwoId}}}","title":"Data Systems","authors":"A. Author","isbn":"978-0-00-000000-0","publisher":null,"publication_year":null,"category_id":null,"language":"en","description":null,"created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","category":null}]""",
                    "0-1/2");
            }

            Assert.EndsWith("/copies", request.RequestUri.AbsolutePath, StringComparison.Ordinal);
            Assert.Contains($"book_id=in.({BookOneId:D},{BookTwoId:D})", query);
            return Page(
                $$$"""[{"book_id":"{{{BookOneId}}}","status":"available"},{"book_id":"{{{BookOneId}}}","status":"on_loan"},{"book_id":"{{{BookTwoId}}}","status":"withdrawn"}]""",
                "0-2/3");
        });
        var service = new SupabaseBookService(
            CreateDataClient(httpClient),
            AdminUser());

        var result = await service.GetBooksAsync(new BookQuery
        {
            SearchText = "R&D,(Architecture)",
            CategoryId = CategoryId,
            Page = 1,
            PageSize = 2,
            SortField = BookSortField.Title
        });

        Assert.Equal(2, result.TotalCount);
        Assert.Equal(2, result.PageSize);
        Assert.Equal("Software Engineering", result.Items[0].CategoryName);
        Assert.Equal(2, result.Items[0].TotalCopies);
        Assert.Equal(1, result.Items[0].AvailableCopies);
        Assert.True(result.Items[0].HasCompleteCopyCounts);
        Assert.Equal(1, result.Items[1].TotalCopies);
        Assert.Equal(0, result.Items[1].AvailableCopies);
    }

    [Fact]
    public async Task BookService_UsesAvailabilityRpcForMembersWithoutReadingCopies()
    {
        using var httpClient = CreateHttpClient(async request =>
        {
            AssertAuthenticated(request);
            if (request.RequestUri!.AbsolutePath.EndsWith("/books", StringComparison.Ordinal))
            {
                Assert.Contains("limit=1000", DecodeQuery(request.RequestUri.Query));
                return Page(
                    $$$"""[{"id":"{{{BookOneId}}}","title":"Clean Architecture","authors":"Robert C. Martin","isbn":"978-0-13-449416-6","publisher":null,"publication_year":2017,"category_id":null,"language":"en","description":null,"created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","category":null}]""",
                    "0-0/1");
            }

            Assert.EndsWith("/rpc/get_books_availability", request.RequestUri.AbsolutePath, StringComparison.Ordinal);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal(
                BookOneId.ToString("D"),
                json.RootElement.GetProperty("p_book_ids")[0].GetString());
            return JsonResponse(
                $$$"""[{"book_id":"{{{BookOneId}}}","available_copies":3}]""");
        });
        var service = new SupabaseBookService(
            CreateDataClient(httpClient),
            MemberUser());

        var result = await service.GetBooksAsync(new BookQuery { PageSize = int.MaxValue });

        var book = Assert.Single(result.Items);
        Assert.Equal(1000, result.PageSize);
        Assert.Equal(3, book.AvailableCopies);
        Assert.False(book.HasCompleteCopyCounts);
        Assert.Equal("3 available", new ViewModels.BookDetailsViewModel(book).CopiesSummary);
    }

    [Fact]
    public async Task BookService_CreatesUpdatesAndDeletesUsingOnlySchemaFields()
    {
        var requestIndex = 0;
        using var httpClient = CreateHttpClient(async request =>
        {
            AssertAuthenticated(request);
            var book = BookRowJson(BookOneId, "A Book");
            switch (requestIndex++)
            {
                case 0:
                    Assert.Equal(HttpMethod.Post, request.Method);
                    Assert.EndsWith("/books", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
                    using (var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync()))
                    {
                        var root = payload.RootElement;
                        Assert.Equal("A Book", root.GetProperty("title").GetString());
                        Assert.False(root.TryGetProperty("id", out _));
                        Assert.False(root.TryGetProperty("total_copies", out _));
                        Assert.False(root.TryGetProperty("available_copies", out _));
                        Assert.False(root.TryGetProperty("cover_image_url", out _));
                    }
                    return JsonResponse($"[{book}]");
                case 1:
                    Assert.Equal(HttpMethod.Get, request.Method);
                    Assert.EndsWith("/copies", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
                    return Page("[]", "*/0");
                case 2:
                    Assert.Equal(HttpMethod.Patch, request.Method);
                    Assert.Contains("id=eq." + BookOneId.ToString("D"), DecodeQuery(request.RequestUri!.Query));
                    return JsonResponse($"[{BookRowJson(BookOneId, "Updated Book")}]");
                case 3:
                    Assert.Equal(HttpMethod.Get, request.Method);
                    return Page("[]", "*/0");
                case 4:
                    Assert.Equal(HttpMethod.Delete, request.Method);
                    Assert.Contains("select=id", DecodeQuery(request.RequestUri!.Query));
                    return JsonResponse($"[{{\"id\":\"{BookOneId:D}\"}}]");
                default:
                    throw new InvalidOperationException("Unexpected REST request.");
            }
        });
        var service = new SupabaseBookService(CreateDataClient(httpClient), AdminUser());

        var created = await service.CreateBookAsync(new Book
        {
            Title = "A Book",
            Authors = "An Author",
            Isbn = "978-0-00-000000-1",
            Language = "en"
        });
        var updated = await service.UpdateBookAsync(new Book
        {
            Id = BookOneId,
            Title = "Updated Book",
            Authors = "An Author",
            Isbn = "978-0-00-000000-1",
            Language = "en"
        });
        await service.DeleteBookAsync(BookOneId);

        Assert.Equal(BookOneId, created.Id);
        Assert.Equal(0, created.TotalCopies);
        Assert.Equal("Updated Book", updated.Title);
        Assert.Equal(5, requestIndex);
    }

    [Fact]
    public async Task CopyService_FiltersAndDerivesLoanHistoryFromLoansTable()
    {
        using var httpClient = CreateHttpClient(request =>
        {
            AssertAuthenticated(request);
            var query = DecodeQuery(request.RequestUri!.Query);
            if (request.RequestUri.AbsolutePath.EndsWith("/books", StringComparison.Ordinal))
            {
                // Matching books are resolved first: PostgREST cannot filter on embedded
                // columns inside an "or".
                Assert.Contains("or=(title.ilike.\"*Clean & Data*\",isbn.ilike.\"*Clean & Data*\")", query);
                return JsonResponse($"[{{\"id\":\"{BookOneId:D}\"}}]");
            }

            if (request.RequestUri.AbsolutePath.EndsWith("/copies", StringComparison.Ordinal))
            {
                Assert.Contains("status=eq.available", query);
                Assert.Contains("location=eq.\"Stacks\\, A\"", query);
                Assert.Contains($"or=(inventory_code.ilike.\"*Clean & Data*\",book_id.in.({BookOneId:D}))", query);
                Assert.DoesNotContain("books.title", query);
                Assert.Contains("order=book(title).desc,id.asc", query);
                Assert.Contains("limit=8", query);
                return Page($"[{CopyRowJson(CopyId, BookOneId, "available")}]", "0-0/1");
            }

            Assert.EndsWith("/loans", request.RequestUri.AbsolutePath, StringComparison.Ordinal);
            Assert.Contains("select=copy_id", query);
            return Page($"[{{\"copy_id\":\"{CopyId:D}\"}}]", "0-0/1");
        });
        var service = new SupabaseCopyService(CreateDataClient(httpClient), AdminUser());

        var result = await service.GetCopiesAsync(new CopyQuery
        {
            SearchText = "Clean & Data",
            Status = CopyStatus.Available,
            Location = "Stacks, A",
            SortField = CopySortField.BookTitle,
            SortDescending = true,
            Page = 1,
            PageSize = 8
        });

        var copy = Assert.Single(result.Items);
        Assert.Equal(CopyId, copy.Id);
        Assert.Equal("Clean Architecture", copy.BookTitle);
        Assert.Equal(CopyStatus.Available, copy.Status);
        Assert.True(copy.HasLoanHistory);
    }

    [Fact]
    public async Task CopyService_CreatesUpdatesAndDeletesWithoutSendingDerivedFields()
    {
        var requestIndex = 0;
        var changedCount = 0;
        using var httpClient = CreateHttpClient(async request =>
        {
            AssertAuthenticated(request);
            switch (requestIndex++)
            {
                case 0:
                    Assert.Equal(HttpMethod.Post, request.Method);
                    using (var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync()))
                    {
                        var root = payload.RootElement;
                        Assert.Equal(BookOneId.ToString("D"), root.GetProperty("book_id").GetString());
                        Assert.Equal("available", root.GetProperty("status").GetString());
                        Assert.False(root.TryGetProperty("has_loan_history", out _));
                        Assert.False(root.TryGetProperty("book_title", out _));
                    }
                    return JsonResponse($"[{CopyRowJson(CopyId, BookOneId, "available")}]");
                case 1:
                    Assert.Equal(HttpMethod.Get, request.Method);
                    return Page($"[{CopyRowJson(CopyId, BookOneId, "available")}]", "0-0/1");
                case 2:
                    Assert.EndsWith("/loans", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
                    return Page("[]", "*/0");
                case 3:
                    // Copy edits go through update_copy (books locked before copies), never a PATCH.
                    Assert.Equal(HttpMethod.Post, request.Method);
                    Assert.EndsWith("/rpc/update_copy", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
                    Assert.Contains("book:books(title,isbn)", DecodeQuery(request.RequestUri.Query));
                    using (var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync()))
                    {
                        var root = payload.RootElement;
                        Assert.Equal(CopyId.ToString("D"), root.GetProperty("p_copy_id").GetString());
                        Assert.Equal("available", root.GetProperty("p_expected_status").GetString());
                        Assert.Equal("under_repair", root.GetProperty("p_status").GetString());
                    }
                    return JsonResponse(CopyRowJson(CopyId, BookOneId, "under_repair"));
                case 4:
                    Assert.Equal(HttpMethod.Get, request.Method);
                    return Page($"[{CopyRowJson(CopyId, BookOneId, "under_repair")}]", "0-0/1");
                case 5:
                    Assert.EndsWith("/loans", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
                    return Page("[]", "*/0");
                case 6:
                    Assert.Equal(HttpMethod.Delete, request.Method);
                    return JsonResponse($"[{{\"id\":\"{CopyId:D}\"}}]");
                default:
                    throw new InvalidOperationException("Unexpected REST request.");
            }
        });
        var service = new SupabaseCopyService(CreateDataClient(httpClient), AdminUser());
        service.CopiesChanged += () => changedCount++;

        var created = await service.CreateCopyAsync(new BookCopy
        {
            BookId = BookOneId,
            InventoryCode = "BF-0001-A",
            Location = "Main Floor",
            Status = CopyStatus.Available
        });
        var updated = await service.UpdateCopyAsync(new BookCopy
        {
            Id = CopyId,
            BookId = BookOneId,
            InventoryCode = "BF-0001-A",
            Location = "Main Floor",
            Status = CopyStatus.UnderRepair
        });
        await service.DeleteCopyAsync(CopyId);

        Assert.Equal(CopyId, created.Id);
        Assert.Equal(CopyStatus.UnderRepair, updated.Status);
        Assert.Equal(3, changedCount);
        Assert.Equal(7, requestIndex);
    }

    [Fact]
    public async Task CopyService_DeniesMembersBeforeReadingRestrictedCopies()
    {
        var requestCount = 0;
        using var httpClient = CreateHttpClient(new Func<HttpRequestMessage, HttpResponseMessage>(_ =>
        {
            requestCount++;
            throw new InvalidOperationException("A member must not request the restricted copies table.");
        }));
        var service = new SupabaseCopyService(CreateDataClient(httpClient), MemberUser());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetCopiesAsync());

        Assert.Equal(0, requestCount);
    }

    [Fact]
    public async Task DataClient_SurfacesRlsDenialWithoutLeakingSupabaseResponseBody()
    {
        using var httpClient = CreateHttpClient(_ =>
            new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent(
                    """{"code":"42501","message":"sensitive database detail"}""",
                    Encoding.UTF8,
                    "application/json")
            });
        var dataClient = CreateDataClient(httpClient);

        var exception = await Assert.ThrowsAsync<SupabaseDataException>(() =>
            dataClient.GetPageAsync<BookRowTest>(
                "books",
                new Dictionary<string, string> { ["select"] = "id" },
                1,
                10));

        Assert.Contains("does not have permission", exception.Message);
        Assert.DoesNotContain("sensitive database detail", exception.Message);
    }

    [Fact]
    public async Task DataClient_RetriesRpcAbortedByDeadlock()
    {
        var attempts = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            attempts++;
            return attempts == 1
                ? new HttpResponseMessage(HttpStatusCode.Conflict)
                {
                    Content = new StringContent(
                        """{"code":"40P01","message":"deadlock detected"}""",
                        Encoding.UTF8,
                        "application/json")
                }
                : JsonResponse(CopyRowJson(CopyId, BookOneId, "available"));
        });
        var dataClient = CreateDataClient(httpClient);

        await dataClient.InvokeRpcAsync<BookRowTest>("update_copy", new { p_copy_id = CopyId });

        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task DataClient_DoesNotRetryBusinessRuleErrors()
    {
        var attempts = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            attempts++;
            return new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent(
                    """{"code":"P0001","message":"Copy changed while it was being edited"}""",
                    Encoding.UTF8,
                    "application/json")
            };
        });
        await Assert.ThrowsAsync<SupabaseDataException>(() =>
            CreateDataClient(httpClient).InvokeRpcAsync<BookRowTest>("update_copy", new { p_copy_id = CopyId }));

        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task CopyService_RejectsManualOnLoanStatusWithoutWriting()
    {
        var writes = 0;
        using var httpClient = CreateHttpClient(request =>
        {
            if (request.Method != HttpMethod.Get)
                writes++;
            return request.RequestUri!.AbsolutePath.EndsWith("/loans", StringComparison.Ordinal)
                ? Page("[]", "*/0")
                : Page($"[{CopyRowJson(CopyId, BookOneId, "available")}]", "0-0/1");
        });
        var service = new SupabaseCopyService(CreateDataClient(httpClient), AdminUser());

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateCopyAsync(new BookCopy
        {
            Id = CopyId,
            BookId = BookOneId,
            InventoryCode = "BF-0001-A",
            Location = "Main Floor",
            Status = CopyStatus.OnLoan
        }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateCopyAsync(new BookCopy
        {
            BookId = BookOneId,
            InventoryCode = "BF-0002-A",
            Location = "Main Floor",
            Status = CopyStatus.OnLoan
        }));

        Assert.Equal(0, writes);
    }

    private static SupabaseDataRestClient CreateDataClient(HttpClient httpClient) =>
        new(
            httpClient,
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_fake"),
            new TestAuthenticationService());

    private static HttpClient CreateHttpClient(
        Func<HttpRequestMessage, HttpResponseMessage> handler) =>
        new(new CallbackHttpMessageHandler(handler));

    private static HttpClient CreateHttpClient(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) =>
        new(new CallbackHttpMessageHandler(handler));

    private static IUserSessionService AdminUser() => CreateUserSession("Admin");

    private static IUserSessionService MemberUser() => CreateUserSession("Member");

    private static IUserSessionService CreateUserSession(string role)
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

    private static string BookRowJson(Guid id, string title) =>
        $$$"""{"id":"{{{id:D}}}","title":"{{{title}}}","authors":"An Author","isbn":"978-0-00-000000-1","publisher":null,"publication_year":2020,"category_id":null,"language":"en","description":null,"created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","category":null}""";

    private static string CopyRowJson(Guid id, Guid bookId, string status) =>
        $$$"""{"id":"{{{id:D}}}","book_id":"{{{bookId:D}}}","inventory_code":"BF-0001-A","location":"Main Floor","status":"{{{status}}}","created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","book":{"title":"Clean Architecture","isbn":"978-0-13-449416-6"}}""";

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

    private sealed class CallbackHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handler;

        public CallbackHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
            : this(request => Task.FromResult(handler(request)))
        {
        }

        public CallbackHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) =>
            _handler = handler;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            _handler(request);
    }

    private sealed class BookRowTest
    {
    }
}
