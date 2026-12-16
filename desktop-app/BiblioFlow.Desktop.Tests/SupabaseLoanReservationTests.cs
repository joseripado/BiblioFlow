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

public sealed class SupabaseLoanReservationTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.Parse("2fbbd37f-0348-4f85-8fd5-173dcae4e63e");
    private static readonly Guid MemberId = Guid.Parse("6b0e8f5c-5f3e-4f61-9a0c-1d2e3f4a5b6c");
    private static readonly Guid BookId = Guid.Parse("a39b4729-3e73-46dc-af1b-78dc45a9473b");
    private static readonly Guid OtherBookId = Guid.Parse("3205ff4d-6d3e-41a6-aadb-2cab9d025e0d");
    private static readonly Guid CopyId = Guid.Parse("17577530-f178-4d21-906f-161276e35f69");
    private static readonly Guid OtherCopyId = Guid.Parse("27577530-f178-4d21-906f-161276e35f69");
    private static readonly Guid LoanId = Guid.Parse("8f2f1171-5405-4074-a142-d6cbdde26a78");
    private static readonly Guid ReservationId = Guid.Parse("9e2f1171-5405-4074-a142-d6cbdde26a78");
    private static readonly Guid SecondReservationId = Guid.Parse("ae2f1171-5405-4074-a142-d6cbdde26a78");

    // ---------- Loans ----------

    [Fact]
    public async Task Loans_OverdueFilterUsesStoredAndDerivedOverdueAndMapsEmbeddedRecords()
    {
        HttpRequestMessage? captured = null;
        using var httpClient = CreateHttpClient(request =>
        {
            captured = request;
            return Page($"[{LoanJson(LoanId, "active", Now.AddDays(-20), Now.AddDays(-6))}]", "0-0/1");
        });
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var result = await service.GetLoansAsync(new LoanQuery
        {
            OverdueOnly = true,
            SortField = LoanSortField.Member,
            SortDescending = false,
            Page = 1,
            PageSize = 5
        });

        AssertAuthenticated(captured!);
        Assert.EndsWith("/rest/v1/loans", captured!.RequestUri!.AbsolutePath, StringComparison.Ordinal);
        var query = DecodeQuery(captured.RequestUri.Query);
        Assert.Contains("profiles(id,full_name,email,role,status,created_at)", query);
        Assert.Contains("copies(id,book_id,inventory_code,location,status,created_at,updated_at,books(id,title,isbn,authors))", query);
        Assert.Contains("and=(or(status.eq.overdue,and(status.eq.active,due_date.lt.\"2026-06-01T12:00:00.000Z\")))", query);
        Assert.Contains("order=profiles(full_name).asc,id.asc", query);
        Assert.Contains("limit=5", query);

        var item = Assert.Single(result.Items);
        Assert.Equal(LoanStatus.Overdue, item.Status);
        Assert.Equal("Ana Member", item.MemberName);
        Assert.Equal("BF-0001-A", item.InventoryCode);
        Assert.Equal("Clean Architecture", item.BookTitle);
        Assert.Equal(1, item.RenewalsCount);
        Assert.False(item.CanRenew);
    }

    [Fact]
    public async Task Loans_ActiveFilterExcludesLoansPastTheirDueDate()
    {
        string? query = null;
        using var httpClient = CreateHttpClient(request =>
        {
            query = DecodeQuery(request.RequestUri!.Query);
            return Page("[]", "*/0");
        });
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        await service.GetLoansAsync(new LoanQuery { Status = LoanStatus.Active });

        Assert.Contains("status=eq.active", query);
        Assert.Contains("due_date=gte.2026-06-01T12:00:00.000Z", query);
        Assert.DoesNotContain("and=", query);
    }

    [Fact]
    public async Task Loans_SearchResolvesMembersCopiesAndBooksBeforeQueryingLoans()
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
                return JsonResponse($$"""[{"id":"{{BookId}}"}]""");
            if (path.EndsWith("/copies", StringComparison.Ordinal))
            {
                return query.Contains("book_id=in.", StringComparison.Ordinal)
                    ? JsonResponse($$"""[{"id":"{{OtherCopyId}}"}]""")
                    : JsonResponse($$"""[{"id":"{{CopyId}}"}]""");
            }

            return Page("[]", "*/0");
        });
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        await service.GetLoansAsync(new LoanQuery { SearchText = "clean" });

        Assert.Contains(requests, r => r.Path.EndsWith("/profiles", StringComparison.Ordinal) &&
                                       r.Query.Contains("or=(full_name.ilike.\"*clean*\",email.ilike.\"*clean*\")"));
        Assert.Contains(requests, r => r.Path.EndsWith("/books", StringComparison.Ordinal) &&
                                       r.Query.Contains("title=ilike.\"*clean*\""));
        Assert.Contains(requests, r => r.Query.Contains($"book_id=in.({BookId:D})"));
        var loansQuery = requests.Single(r => r.Path.EndsWith("/loans", StringComparison.Ordinal)).Query;
        Assert.Contains($"user_id.in.({MemberId:D})", loansQuery);
        Assert.Contains("copy_id.in.(", loansQuery);
        Assert.Contains(CopyId.ToString("D"), loansQuery);
        Assert.Contains(OtherCopyId.ToString("D"), loansQuery);
    }

    [Fact]
    public async Task Loans_SearchWithoutMatchesReturnsEmptyPageWithoutQueryingLoans()
    {
        var loanRequests = 0;
        using var httpClient = CreateHttpClient(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/loans", StringComparison.Ordinal))
                loanRequests++;
            return JsonResponse("[]");
        });
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var result = await service.GetLoansAsync(new LoanQuery { SearchText = "nothing" });

        Assert.Empty(result.Items);
        Assert.Equal(0, result.TotalCount);
        Assert.Equal(0, loanRequests);
    }

    [Fact]
    public async Task CreateLoan_CallsCreateLoanRpcWithoutClientSuppliedDates()
    {
        string? body = null;
        string? path = null;
        using var httpClient = CreateHttpClient(async request =>
        {
            AssertAuthenticated(request);
            path = request.RequestUri!.AbsolutePath;
            body = await request.Content!.ReadAsStringAsync();
            return JsonResponse(LoanJson(LoanId, "active", Now, Now.AddDays(14), includeEmbeds: false));
        });
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var loan = await service.CreateLoanAsync(MemberId, CopyId);

        Assert.EndsWith("/rest/v1/rpc/create_loan", path, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(body!);
        Assert.Equal(CopyId.ToString("D"), json.RootElement.GetProperty("p_copy_id").GetString());
        Assert.Equal(MemberId.ToString("D"), json.RootElement.GetProperty("p_user_id").GetString());
        Assert.Equal(2, json.RootElement.EnumerateObject().Count());
        Assert.Equal(LoanId, loan.Id);
        Assert.Equal(Now.AddDays(14).LocalDateTime, loan.DueDate);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "P0001", "Outstanding reservations have priority over a new loan", typeof(InvalidOperationException))]
    [InlineData(HttpStatusCode.BadRequest, "P0001", "Borrower must have an active profile", typeof(InvalidOperationException))]
    [InlineData(HttpStatusCode.BadRequest, "P0001", "Copy is not available for loan", typeof(InvalidOperationException))]
    [InlineData(HttpStatusCode.BadRequest, "P0001", "Copy not found", typeof(KeyNotFoundException))]
    [InlineData(HttpStatusCode.Forbidden, "42501", "Only authenticated librarians or admins can create loans", typeof(UnauthorizedAccessException))]
    [InlineData(HttpStatusCode.BadRequest, "P0001", "Some unexpected database text", typeof(SupabaseDataException))]
    public async Task CreateLoan_MapsRpcErrorsWithoutLeakingUnknownDatabaseText(
        HttpStatusCode statusCode,
        string code,
        string databaseMessage,
        Type expected)
    {
        using var httpClient = CreateHttpClient(_ => ErrorResponse(statusCode, code, databaseMessage));
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => service.CreateLoanAsync(MemberId, CopyId));

        Assert.IsType(expected, exception);
        if (expected == typeof(SupabaseDataException))
            Assert.DoesNotContain(databaseMessage, exception.Message);
    }

    [Fact]
    public async Task RegisterReturn_RejectsAlreadyReturnedLoansWithoutCallingRpc()
    {
        var rpcCalls = 0;
        using var httpClient = CreateHttpClient(request =>
        {
            if (request.Method == HttpMethod.Post)
                rpcCalls++;
            return JsonResponse($"[{LoanJson(LoanId, "returned", Now.AddDays(-10), Now.AddDays(4), returnDate: Now.AddDays(-1))}]");
        });
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RegisterReturnAsync(LoanId));

        Assert.Equal("This loan has already been returned.", exception.Message);
        Assert.Equal(0, rpcCalls);
    }

    [Fact]
    public async Task RegisterReturn_CallsReturnLoanRpc()
    {
        string? rpcPath = null;
        string? rpcBody = null;
        using var httpClient = CreateHttpClient(async request =>
        {
            if (request.Method == HttpMethod.Get)
                return JsonResponse($"[{LoanJson(LoanId, "active", Now.AddDays(-3), Now.AddDays(11))}]");

            rpcPath = request.RequestUri!.AbsolutePath;
            rpcBody = await request.Content!.ReadAsStringAsync();
            return JsonResponse(LoanJson(LoanId, "returned", Now.AddDays(-3), Now.AddDays(11), returnDate: Now, includeEmbeds: false));
        });
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var loan = await service.RegisterReturnAsync(LoanId);

        Assert.EndsWith("/rest/v1/rpc/return_loan", rpcPath, StringComparison.Ordinal);
        Assert.Equal($$"""{"p_loan_id":"{{LoanId:D}}"}""", rpcBody);
        Assert.Equal(LoanStatus.Returned, loan.Status);
        Assert.NotNull(loan.ReturnDate);
    }

    [Fact]
    public async Task RenewLoan_CallsRenewLoanRpcAndMapsRenewalLimit()
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(request =>
        {
            calls++;
            Assert.EndsWith("/rest/v1/rpc/renew_loan", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
            return calls == 1
                ? JsonResponse(LoanJson(LoanId, "active", Now.AddDays(-3), Now.AddDays(25), renewals: 2, includeEmbeds: false))
                : ErrorResponse(HttpStatusCode.BadRequest, "P0001", "Loan renewal limit reached");
        });
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var renewed = await service.RenewLoanAsync(LoanId);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RenewLoanAsync(LoanId));

        Assert.Equal(2, renewed.RenewalsCount);
        Assert.Equal("This loan has reached the limit of 2 renewals.", exception.Message);
    }

    [Fact]
    public async Task AvailableCopies_ExcludeBooksWithOutstandingReservations()
    {
        string? reservationQuery = null;
        using var httpClient = CreateHttpClient(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/reservations", StringComparison.Ordinal))
            {
                reservationQuery = DecodeQuery(request.RequestUri.Query);
                return Page($$"""[{"book_id":"{{OtherBookId}}"}]""", "0-0/1");
            }

            Assert.Contains("status=eq.available", DecodeQuery(request.RequestUri.Query));
            return Page(
                $"[{CopyJson(CopyId, BookId, "available", embedBook: true)},{CopyJson(OtherCopyId, OtherBookId, "available", embedBook: true)}]",
                "0-1/2");
        });
        var service = new SupabaseLoanService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var loanable = await service.GetLoanableCopiesAsync();

        Assert.Contains("status=in.(pending,ready_for_pickup)", reservationQuery);
        Assert.Equal(CopyId, Assert.Single(loanable.Copies).Id);
        Assert.Equal(1, loanable.HeldForReservationsCount);
    }

    [Fact]
    public async Task LoanOperations_RequireActiveStaffBeforeAnyRequest()
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            calls++;
            return JsonResponse("[]");
        });
        var loans = new SupabaseLoanService(CreateDataClient(httpClient), Member(), new FixedTime(Now));
        var reservations = new SupabaseReservationService(CreateDataClient(httpClient), Member(), new FixedTime(Now));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => loans.GetLoansAsync(new LoanQuery()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => loans.CreateLoanAsync(MemberId, CopyId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => loans.RenewLoanAsync(LoanId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reservations.PickupReservationAsync(ReservationId));
        Assert.False(reservations.CanProcessPickups);
        Assert.Equal(0, calls);
    }

    // ---------- Reservations ----------

    [Fact]
    public async Task Reservations_ReadWithDisambiguatedCopyEmbedAndComputeFifoQueuePositions()
    {
        var requests = new List<string>();
        using var httpClient = CreateHttpClient(request =>
        {
            var query = DecodeQuery(request.RequestUri!.Query);
            requests.Add(query);
            if (query.Contains("status=eq.pending", StringComparison.Ordinal) &&
                query.Contains("select=id,book_id", StringComparison.Ordinal))
            {
                return Page(
                    $$"""[{"id":"{{ReservationId}}","book_id":"{{BookId}}"},{"id":"{{SecondReservationId}}","book_id":"{{BookId}}"}]""",
                    "0-1/2");
            }

            return Page($"[{ReservationJson(SecondReservationId, "pending", null, null)}]", "0-0/1");
        });
        var service = new SupabaseReservationService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var result = await service.GetReservationsAsync(new ReservationQuery
        {
            Status = ReservationStatus.Pending,
            SortField = ReservationSortField.BookTitle,
            SortDescending = false
        });

        var listQuery = requests[0];
        Assert.Contains("copy:copies!reservations_copy_id_fkey(", listQuery);
        Assert.Contains("books(id,title,isbn,authors)", listQuery);
        Assert.Contains("status=eq.pending", listQuery);
        Assert.Contains("order=books(title).asc,queue_sequence.asc", listQuery);
        Assert.Contains("order=requested_at.asc,queue_sequence.asc", requests[1]);
        Assert.Contains($"book_id=in.({BookId:D})", requests[1]);

        var item = Assert.Single(result.Items);
        Assert.Equal(2, item.QueuePosition);
        Assert.Equal("—", item.InventoryCode);
    }

    [Fact]
    public async Task Reservations_ReadyPastPickupDeadlineIsPresentedAsExpired()
    {
        string? query = null;
        using var httpClient = CreateHttpClient(request =>
        {
            query = DecodeQuery(request.RequestUri!.Query);
            return Page(
                $"[{ReservationJson(ReservationId, "ready_for_pickup", CopyId, Now.AddHours(-1))}]",
                "0-0/1");
        });
        var service = new SupabaseReservationService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var result = await service.GetReservationsAsync(new ReservationQuery { Status = ReservationStatus.Expired });

        Assert.Contains(
            "and=(or(status.eq.expired,and(status.eq.ready_for_pickup,pickup_deadline.lte.\"2026-06-01T12:00:00.000Z\")))",
            query);
        var item = Assert.Single(result.Items);
        Assert.Equal(ReservationStatus.Expired, item.Status);
        Assert.Equal("BF-0001-A", item.InventoryCode);
    }

    [Fact]
    public async Task Reservations_ReadyFilterOnlyIncludesReservationsWithinDeadline()
    {
        string? query = null;
        using var httpClient = CreateHttpClient(request =>
        {
            query = DecodeQuery(request.RequestUri!.Query);
            return Page("[]", "*/0");
        });
        var service = new SupabaseReservationService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        await service.GetReservationsAsync(new ReservationQuery { Status = ReservationStatus.ReadyForPickup });

        Assert.Contains("status=eq.ready_for_pickup", query);
        Assert.Contains("pickup_deadline=gt.2026-06-01T12:00:00.000Z", query);
    }

    [Fact]
    public async Task CancelReservation_ChecksCurrentStateThenCallsCancelReservationRpc()
    {
        var rpcCalls = new List<(string Path, string Body)>();
        using var httpClient = CreateHttpClient(async request =>
        {
            if (request.Method == HttpMethod.Get)
                return JsonResponse($"[{ReservationJson(ReservationId, "ready_for_pickup", CopyId, Now.AddHours(10))}]");

            rpcCalls.Add((request.RequestUri!.AbsolutePath, await request.Content!.ReadAsStringAsync()));
            return rpcCalls.Count == 1
                ? JsonResponse(ReservationJson(ReservationId, "cancelled", null, null, includeEmbeds: false))
                : ErrorResponse(HttpStatusCode.BadRequest, "P0001", "Only pending or ready reservations can be cancelled");
        });
        var service = new SupabaseReservationService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var cancelled = await service.CancelReservationAsync(ReservationId);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CancelReservationAsync(ReservationId));

        Assert.EndsWith("/rest/v1/rpc/cancel_reservation", rpcCalls[0].Path, StringComparison.Ordinal);
        Assert.Equal($$"""{"p_reservation_id":"{{ReservationId:D}}"}""", rpcCalls[0].Body);
        Assert.Equal(ReservationStatus.Cancelled, cancelled.Status);
        Assert.Equal("Only pending or ready-for-pickup reservations can be cancelled.", exception.Message);
    }

    [Fact]
    public async Task PickupReservation_ChecksCurrentStateThenCallsPickupRpc()
    {
        var rpcCalls = 0;
        string? path = null;
        using var httpClient = CreateHttpClient(request =>
        {
            if (request.Method == HttpMethod.Get)
                return JsonResponse($"[{ReservationJson(ReservationId, "ready_for_pickup", CopyId, Now.AddHours(10))}]");

            rpcCalls++;
            path = request.RequestUri!.AbsolutePath;
            return rpcCalls == 1
                ? JsonResponse(ReservationJson(ReservationId, "completed", CopyId, Now.AddHours(10), includeEmbeds: false))
                : ErrorResponse(HttpStatusCode.BadRequest, "P0001", "Reservation is not available for pickup");
        });
        var service = new SupabaseReservationService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var completed = await service.PickupReservationAsync(ReservationId);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.PickupReservationAsync(ReservationId));

        Assert.EndsWith("/rest/v1/rpc/pickup_reservation", path, StringComparison.Ordinal);
        Assert.Equal(ReservationStatus.Completed, completed.Status);
        Assert.Contains("72-hour pickup deadline", exception.Message);
    }

    [Theory]
    [InlineData("cancelled", false)]
    [InlineData("completed", false)]
    [InlineData("expired", false)]
    [InlineData("ready_for_pickup", true)]
    public async Task CancelReservation_RejectsClosedOrLapsedReservationsWithoutCallingRpc(string status, bool lapsedDeadline)
    {
        var rpcCalls = 0;
        using var httpClient = CreateHttpClient(request =>
        {
            if (request.Method == HttpMethod.Post)
                rpcCalls++;
            var deadline = status == "ready_for_pickup" ? Now.AddHours(lapsedDeadline ? -1 : 10) : (DateTimeOffset?)null;
            var copy = status == "ready_for_pickup" ? CopyId : (Guid?)null;
            return JsonResponse($"[{ReservationJson(ReservationId, status, copy, deadline)}]");
        });
        var service = new SupabaseReservationService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CancelReservationAsync(ReservationId));

        Assert.Equal("Only pending or ready-for-pickup reservations can be cancelled.", exception.Message);
        Assert.Equal(0, rpcCalls);
    }

    [Theory]
    [InlineData("pending", false)]
    [InlineData("cancelled", false)]
    [InlineData("expired", false)]
    [InlineData("completed", false)]
    [InlineData("ready_for_pickup", true)]
    public async Task PickupReservation_RejectsReservationsThatAreNotReadyWithoutCallingRpc(string status, bool lapsedDeadline)
    {
        var rpcCalls = 0;
        using var httpClient = CreateHttpClient(request =>
        {
            if (request.Method == HttpMethod.Post)
                rpcCalls++;
            if (request.RequestUri!.Query.Contains("select=id%2Cbook_id", StringComparison.Ordinal))
                return Page("[]", "*/0");
            var deadline = status == "ready_for_pickup" ? Now.AddHours(lapsedDeadline ? -1 : 10) : (DateTimeOffset?)null;
            var copy = status == "ready_for_pickup" ? CopyId : (Guid?)null;
            return JsonResponse($"[{ReservationJson(ReservationId, status, copy, deadline)}]");
        });
        var service = new SupabaseReservationService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.PickupReservationAsync(ReservationId));
        Assert.Equal(0, rpcCalls);
    }

    [Fact]
    public async Task CreateReservation_IsUnsupportedForStaffAndSendsNoRequest()
    {
        var calls = 0;
        using var httpClient = CreateHttpClient(_ =>
        {
            calls++;
            return JsonResponse("{}");
        });
        var service = new SupabaseReservationService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));

        Assert.False(service.CanCreateReservations);
        Assert.True(service.CanProcessPickups);
        var exception = await Assert.ThrowsAsync<NotSupportedException>(() =>
            service.CreateReservationAsync(MemberId, BookId));
        await Assert.ThrowsAsync<NotSupportedException>(() => service.DispatchPendingReservationsAsync(BookId));
        Assert.Contains("on behalf of a member", exception.Message);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void ReservationsViewModel_DisablesCreationAndExplainsTheLimitation()
    {
        using var httpClient = CreateHttpClient(_ => JsonResponse("[]"));
        var service = new SupabaseReservationService(CreateDataClient(httpClient), Staff(), new FixedTime(Now));
        var viewModel = new ReservationsViewModel(
            service,
            new NoDialogs(),
            new SearchStateService(),
            new RecordingErrorReporter());

        Assert.False(viewModel.NewReservationCommand.CanExecute(null));
        Assert.True(viewModel.HasReservationCreationNotice);
        Assert.Contains("Staff cannot reserve on behalf of a member", viewModel.ReservationCreationNotice);
        Assert.True(viewModel.CanProcessPickups);
    }

    [Fact]
    public void SupabaseComposition_KeepsSharedLoanAndReservationServicesOnMocks()
    {
        using var provider = CompositionRoot.BuildForSupabase(
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_fake"));

        Assert.IsType<MockLoanService>(provider.GetRequiredService<ILoanService>());
        Assert.IsType<MockReservationService>(provider.GetRequiredService<IReservationService>());
        Assert.NotNull(provider.GetRequiredService<SupabaseLoanService>());
        Assert.NotNull(provider.GetRequiredService<SupabaseReservationService>());
    }

    // ---------- Helpers ----------

    private static string LoanJson(
        Guid id,
        string status,
        DateTimeOffset loanDate,
        DateTimeOffset dueDate,
        DateTimeOffset? returnDate = null,
        int renewals = 1,
        bool includeEmbeds = true)
    {
        var loan = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["user_id"] = MemberId,
            ["copy_id"] = CopyId,
            ["loan_date"] = loanDate,
            ["due_date"] = dueDate,
            ["return_date"] = returnDate,
            ["renewals_count"] = renewals,
            ["status"] = status,
            ["created_at"] = loanDate,
            ["updated_at"] = loanDate
        };
        if (includeEmbeds)
        {
            loan["profiles"] = Profile();
            loan["copies"] = JsonSerializer.Deserialize<JsonElement>(CopyJson(CopyId, BookId, "on_loan", embedBook: true));
        }

        return JsonSerializer.Serialize(loan);
    }

    private static string ReservationJson(
        Guid id,
        string status,
        Guid? copyId,
        DateTimeOffset? pickupDeadline,
        bool includeEmbeds = true)
    {
        var reservation = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["queue_sequence"] = 7,
            ["user_id"] = MemberId,
            ["book_id"] = BookId,
            ["copy_id"] = copyId,
            ["requested_at"] = Now.AddDays(-2),
            ["pickup_deadline"] = pickupDeadline,
            ["status"] = status,
            ["created_at"] = Now.AddDays(-2),
            ["updated_at"] = Now.AddDays(-1)
        };
        if (includeEmbeds)
        {
            reservation["profiles"] = Profile();
            reservation["books"] = new { id = BookId, title = "Clean Architecture", isbn = "978-0-13-449416-6", authors = "Robert C. Martin" };
            reservation["copy"] = copyId is null
                ? null
                : JsonSerializer.Deserialize<JsonElement>(CopyJson(copyId.Value, BookId, "reserved", embedBook: false));
        }

        return JsonSerializer.Serialize(reservation);
    }

    private static object Profile() => new
    {
        id = MemberId,
        full_name = "Ana Member",
        email = "ana@example.org",
        role = "member",
        status = "active",
        created_at = "2026-01-01T00:00:00Z"
    };

    private static string CopyJson(Guid id, Guid bookId, string status, bool embedBook) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = id,
            ["book_id"] = bookId,
            ["inventory_code"] = id == CopyId ? "BF-0001-A" : "BF-0002-A",
            ["location"] = "Main Floor",
            ["status"] = status,
            ["created_at"] = "2026-01-01T00:00:00Z",
            ["updated_at"] = "2026-01-02T00:00:00Z",
            ["books"] = embedBook
                ? new { id = bookId, title = "Clean Architecture", isbn = "978-0-13-449416-6", authors = "Robert C. Martin" }
                : null
        });

    private static IUserSessionService Staff() => Session("Librarian");

    private static IUserSessionService Member() => Session("Member");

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
        new(new CallbackHttpMessageHandler(request => Task.FromResult(handler(request))));

    private static HttpClient CreateHttpClient(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) =>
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

    private static HttpResponseMessage ErrorResponse(HttpStatusCode statusCode, string code, string message) =>
        new(statusCode)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { code, message, details = (string?)null, hint = (string?)null }),
                Encoding.UTF8,
                "application/json")
        };

    private static string DecodeQuery(string query) =>
        Uri.UnescapeDataString(query.TrimStart('?'));

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class NoDialogs : IReservationDialogService
    {
        public Task<Reservation?> ShowCreateReservationAsync() => Task.FromResult<Reservation?>(null);
        public Task ShowReservationDetailsAsync(ReservationListItem reservation) => Task.CompletedTask;
        public Task<bool> ConfirmCancelReservationAsync(ReservationListItem reservation) => Task.FromResult(false);
    }

    private sealed class RecordingErrorReporter : IUserFacingErrorReporter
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
        Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            handler(request);
    }
}
