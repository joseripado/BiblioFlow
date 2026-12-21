using System.Net.Http;
using BiblioFlow.Desktop.Dao;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

/// <summary>Tests for the DAO and Factory patterns (the Singleton has its own test class).</summary>
public sealed class DesignPatternTests
{
    private static readonly Guid BookId = Guid.Parse("a39b4729-3e73-46dc-af1b-78dc45a9473b");
    private static readonly Guid CopyId = Guid.Parse("17577530-f178-4d21-906f-161276e35f69");
    private static readonly Guid MemberId = Guid.Parse("6b0e8f5c-5f3e-4f61-9a0c-1d2e3f4a5b6c");

    [Fact]
    public void DaoFactory_BuildsEachSupabaseDao()
    {
        IDaoFactory factory = new DaoFactory(CreateDataClient());

        Assert.IsType<SupabaseBookDao>(factory.CreateBookDao());
        Assert.IsType<SupabaseCopyDao>(factory.CreateCopyDao());
        Assert.IsType<SupabaseLoanDao>(factory.CreateLoanDao());
    }

    [Fact]
    public void CompositionRoot_BuildsSupabaseServicesThroughTheDaoFactory()
    {
        using var provider = CompositionRoot.BuildForSupabase(
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_test"));

        Assert.IsType<DaoFactory>(provider.GetRequiredService<IDaoFactory>());
        Assert.NotNull(provider.GetRequiredService<SupabaseBookService>());
        Assert.NotNull(provider.GetRequiredService<SupabaseCopyService>());
        Assert.NotNull(provider.GetRequiredService<SupabaseLoanService>());
    }

    [Fact]
    public async Task BookService_DelegatesReadsAndWritesToTheBookDao()
    {
        var dao = new FakeBookDao();
        var service = new SupabaseBookService(dao, Session("Admin"));

        var book = await service.GetBookByIdAsync(BookId);
        var created = await service.CreateBookAsync(new Book { Title = "T", Authors = "A", Isbn = "1" });

        Assert.Equal(BookId, book!.Id);
        Assert.Equal(3, book.TotalCopies);
        Assert.Equal(BookId, created.Id);
        Assert.Equal(["GetById", "GetCopyCounts", "Insert", "GetCopyCounts"], dao.Calls);
    }

    [Fact]
    public async Task BookService_KeepsPermissionChecksBeforeCallingTheDao()
    {
        var dao = new FakeBookDao();
        var service = new SupabaseBookService(dao, Session("Member"));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.CreateBookAsync(new Book { Title = "T", Authors = "A", Isbn = "1" }));

        Assert.Empty(dao.Calls);
    }

    [Fact]
    public async Task CopyService_DelegatesToTheCopyDao()
    {
        var dao = new FakeCopyDao();
        var service = new SupabaseCopyService(dao, Session("Librarian"));

        var locations = await service.GetLocationsAsync();
        var copy = await service.GetCopyByIdAsync(CopyId);

        Assert.Equal(["Main Floor"], locations);
        Assert.True(copy!.HasLoanHistory);
        Assert.Equal(["GetLocations", "GetById", "GetCopyIdsWithLoans"], dao.Calls);
    }

    [Fact]
    public async Task LoanService_DelegatesToTheLoanDaoAndKeepsTheReservationRule()
    {
        var dao = new FakeLoanDao();
        var service = new SupabaseLoanService(dao, Session("Librarian"), TimeProvider.System);

        var loan = await service.CreateLoanAsync(MemberId, CopyId);
        var loanable = await service.GetLoanableCopiesAsync();

        Assert.Equal((CopyId, MemberId), dao.CreatedLoan);
        Assert.Equal(CopyId, loan.CopyId);
        // The copy of the book with a pending reservation is held back by the service rule.
        Assert.Empty(loanable.Copies);
        Assert.Equal(1, loanable.HeldForReservationsCount);
    }

    private static SupabaseDataRestClient CreateDataClient() =>
        new(
            new HttpClient(),
            new SupabaseConfiguration("https://example.supabase.co", "sb_publishable_test"),
            new UnusedAuthenticationService());

    private static IUserSessionService Session(string role)
    {
        var session = new AuthenticatedUserSessionService();
        session.SetAuthenticatedUser(new UserSession
        {
            UserId = Guid.NewGuid(),
            FullName = "Test User",
            RoleLabel = role,
            Email = "test@example.com",
            Initials = "TU",
            Status = ProfileStatus.Active
        });
        return session;
    }

    private static BookCopy Copy() => new()
    {
        Id = CopyId,
        BookId = BookId,
        InventoryCode = "BF-0001",
        Location = "Main Floor",
        Status = CopyStatus.Available,
        BookTitle = "Clean Code",
        BookIsbn = "978"
    };

    private sealed class FakeBookDao : IBookDao
    {
        public List<string> Calls { get; } = [];

        public Task<IReadOnlyList<Category>> GetCategoriesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Category>>([]);

        public Task<PagedResult<Book>> GetPageAsync(BookQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Book?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        {
            Calls.Add("GetById");
            return Task.FromResult<Book?>(new Book { Id = id, Title = "T", Authors = "A", Isbn = "1" });
        }

        public Task<IReadOnlyList<Book>> InsertAsync(Book book, CancellationToken cancellationToken = default)
        {
            Calls.Add("Insert");
            return Task.FromResult<IReadOnlyList<Book>>([new Book { Id = BookId, Title = book.Title, Authors = book.Authors, Isbn = book.Isbn }]);
        }

        public Task<IReadOnlyList<Book>> UpdateAsync(Book book, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, (int Total, int Available)>> GetCopyCountsAsync(
            IReadOnlyList<Guid> bookIds,
            CancellationToken cancellationToken = default)
        {
            Calls.Add("GetCopyCounts");
            return Task.FromResult<IReadOnlyDictionary<Guid, (int Total, int Available)>>(
                bookIds.ToDictionary(id => id, _ => (3, 1)));
        }

        public Task<IReadOnlyList<(Guid BookId, long AvailableCopies)>> GetPublicAvailabilityAsync(
            IReadOnlyList<Guid> bookIds,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeCopyDao : ICopyDao
    {
        public List<string> Calls { get; } = [];

        public Task<List<BookCopy>> GetAllAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PagedResult<BookCopy>> GetPageAsync(CopyQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<BookCopy?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        {
            Calls.Add("GetById");
            return Task.FromResult<BookCopy?>(Copy());
        }

        public Task<IReadOnlyList<string>> GetLocationsAsync(CancellationToken cancellationToken = default)
        {
            Calls.Add("GetLocations");
            return Task.FromResult<IReadOnlyList<string>>(["Main Floor"]);
        }

        public Task<IReadOnlyList<BookCopy>> InsertAsync(BookCopy copy, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<BookCopy> UpdateAsync(BookCopy copy, CopyStatus expectedStatus, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlySet<Guid>> GetCopyIdsWithLoansAsync(
            IReadOnlyList<Guid> copyIds,
            CancellationToken cancellationToken = default)
        {
            Calls.Add("GetCopyIdsWithLoans");
            return Task.FromResult<IReadOnlySet<Guid>>(copyIds.ToHashSet());
        }
    }

    private sealed class FakeLoanDao : ILoanDao
    {
        public (Guid CopyId, Guid MemberId)? CreatedLoan { get; private set; }

        public Task<PagedResult<LoanListItem>> GetPageAsync(LoanQuery query, DateTimeOffset now, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> CountOverdueAsync(DateTimeOffset now, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public Task<LoanListItem?> GetByIdAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<MemberProfile>> GetActiveProfilesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MemberProfile>>([]);

        public Task<IReadOnlyList<BookCopy>> GetAvailableCopiesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BookCopy>>([Copy()]);

        public Task<IReadOnlySet<Guid>> GetBookIdsWithPendingReservationsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid> { BookId });

        public Task<Loan> CreateAsync(Guid copyId, Guid memberId, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            CreatedLoan = (copyId, memberId);
            return Task.FromResult(new Loan { Id = Guid.NewGuid(), CopyId = copyId, MemberId = memberId });
        }

        public Task<Loan> ReturnAsync(Guid loanId, DateTimeOffset now, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Loan> RenewAsync(Guid loanId, DateTimeOffset now, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    // The factory test never sends a request, so the authentication service is never used.
    private sealed class UnusedAuthenticationService : IAuthenticationService
    {
        public Task<AuthenticationResult> RestoreSessionAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AuthenticationResult> SignInAsync(string email, string password, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SignOutAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
