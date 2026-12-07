using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.Services.Mock;
using BiblioFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class ReservationTests
{
    [Fact]
    public async Task ReservationService_SearchesFiltersSortsAndPaginates()
    {
        using var provider = CompositionRoot.Build();
        var service = provider.GetRequiredService<IReservationService>();

        var all = await service.GetReservationsAsync(new ReservationQuery { PageSize = 100 });
        Assert.NotEmpty(all.Items);

        var first = all.Items[0];
        var search = await service.GetReservationsAsync(new ReservationQuery
        {
            SearchText = first.MemberName,
            PageSize = 100
        });
        Assert.Contains(search.Items, item => item.Id == first.Id);

        var status = await service.GetReservationsAsync(new ReservationQuery
        {
            Status = first.Status,
            PageSize = 100
        });
        Assert.All(status.Items, item => Assert.Equal(first.Status, item.Status));

        var dateFiltered = await service.GetReservationsAsync(new ReservationQuery
        {
            RequestedFrom = DateTime.UtcNow.Date.AddDays(1),
            PageSize = 100
        });
        Assert.Empty(dateFiltered.Items);
        await Assert.ThrowsAsync<ArgumentException>(() => service.GetReservationsAsync(
            new ReservationQuery
            {
                RequestedFrom = DateTime.UtcNow.Date.AddDays(1),
                RequestedThrough = DateTime.UtcNow.Date
            }));

        var firstPage = await service.GetReservationsAsync(new ReservationQuery
        {
            Page = 1,
            PageSize = 1
        });
        var secondPage = await service.GetReservationsAsync(new ReservationQuery
        {
            Page = 2,
            PageSize = 1
        });
        Assert.Single(firstPage.Items);
        Assert.Single(secondPage.Items);
        Assert.NotEqual(firstPage.Items[0].Id, secondPage.Items[0].Id);

        var sorted = await service.GetReservationsAsync(new ReservationQuery
        {
            SortField = ReservationSortField.BookTitle,
            SortDescending = false,
            PageSize = 100
        });
        Assert.True(sorted.Items.Zip(sorted.Items.Skip(1),
            (left, right) => string.Compare(
                left.BookTitle, right.BookTitle, StringComparison.OrdinalIgnoreCase) <= 0)
            .All(isOrdered => isOrdered));
    }

    [Fact]
    public async Task ReservationService_CreatesCancelsAndPreventsDuplicateActiveReservations()
    {
        using var provider = CompositionRoot.Build();
        var reservationService = provider.GetRequiredService<IReservationService>();
        var copyService = provider.GetRequiredService<ICopyService>();
        var (member, book) = await FindReservableBookAsync(provider);

        var reservation = await reservationService.CreateReservationAsync(member.Id, book.Id);
        Assert.Equal(member.Id, reservation.MemberId);
        Assert.Equal(book.Id, reservation.BookId);
        Assert.Equal(ReservationStatus.ReadyForPickup, reservation.Status);
        Assert.NotNull(reservation.CopyId);
        Assert.Equal(CopyStatus.Reserved, (await copyService.GetCopyByIdAsync(reservation.CopyId.Value))!.Status);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            reservationService.CreateReservationAsync(member.Id, book.Id));

        var cancelled = await reservationService.CancelReservationAsync(reservation.Id);
        Assert.Equal(ReservationStatus.Cancelled, cancelled.Status);
        Assert.Equal(reservation.CopyId, cancelled.CopyId);
        Assert.Equal(CopyStatus.Available, (await copyService.GetCopyByIdAsync(reservation.CopyId.Value))!.Status);
        Assert.False(await reservationService.HasOutstandingReservationsAsync(book.Id));
    }

    [Fact]
    public async Task ReservationService_ValidatesMemberAndBookEligibility()
    {
        using var provider = CompositionRoot.Build();
        var reservationService = provider.GetRequiredService<IReservationService>();
        var memberService = provider.GetRequiredService<IMemberService>();
        var allMembers = await memberService.GetMembersAsync(new MemberQuery { PageSize = 100 });
        var inactiveMember = allMembers.Items.First(member => member.Status != ProfileStatus.Active);
        var book = (await reservationService.GetReservableBooksAsync()).First();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            reservationService.CreateReservationAsync(inactiveMember.Id, book.Id));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            reservationService.CreateReservationAsync(Guid.Empty, book.Id));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            reservationService.CreateReservationAsync(Guid.NewGuid(), Guid.Empty));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            reservationService.CreateReservationAsync(Guid.NewGuid(), book.Id));
    }

    [Fact]
    public async Task ReservationService_RestrictsManagementToStaffOperators()
    {
        var session = new StaticUserSessionService("Member");
        var books = new MockBookService();
        var copies = new MockCopyService(books);
        var members = new MockMemberService(session);
        var service = new MockReservationService(
            books,
            copies,
            members,
            session,
            TimeProvider.System);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GetReservationsAsync(new ReservationQuery()));
    }

    [Fact]
    public async Task ReservationService_DispatchesFifoAndCancellationReleasesCopy()
    {
        using var provider = CompositionRoot.Build();
        var reservationService = provider.GetRequiredService<IReservationService>();
        var copyService = provider.GetRequiredService<ICopyService>();
        var members = await reservationService.GetEligibleMembersAsync();
        Assert.True(members.Count >= 2);

        var (book, availableCopies) = await FindBookWithAvailableCopiesAsync(provider);
        foreach (var copy in availableCopies)
        {
            var unavailable = copy.Clone();
            unavailable.Status = CopyStatus.UnderRepair;
            await copyService.UpdateCopyAsync(unavailable);
        }

        var first = await reservationService.CreateReservationAsync(members[0].Id, book.Id);
        var second = await reservationService.CreateReservationAsync(members[1].Id, book.Id);
        Assert.Equal(ReservationStatus.Pending, first.Status);
        Assert.Equal(ReservationStatus.Pending, second.Status);

        var newCopy = await copyService.CreateCopyAsync(new BookCopy
        {
            BookId = book.Id,
            InventoryCode = "RESERVATION-FIFO-001",
            Location = "Main Floor",
            Status = CopyStatus.Available
        });

        await reservationService.DispatchPendingReservationsAsync(book.Id);
        var assignedFirst = await reservationService.GetReservationByIdAsync(first.Id);
        Assert.Equal(ReservationStatus.ReadyForPickup, assignedFirst!.Status);
        Assert.Equal(newCopy.Id, assignedFirst.Copy!.Id);

        await reservationService.CancelReservationAsync(first.Id);
        var assignedSecond = await reservationService.GetReservationByIdAsync(second.Id);
        Assert.Equal(ReservationStatus.ReadyForPickup, assignedSecond!.Status);
        Assert.Equal(newCopy.Id, assignedSecond.Copy!.Id);
        Assert.Equal(CopyStatus.Reserved, (await copyService.GetCopyByIdAsync(newCopy.Id))!.Status);
    }

    [Fact]
    public async Task ReservationService_ExpiresReadyReservationsAndReleasesCopy()
    {
        var clock = new TestTimeProvider(DateTimeOffset.UtcNow);
        var books = new MockBookService();
        var copies = new MockCopyService(books);
        var service = new MockReservationService(
            books,
            copies,
            new MockMemberService(new MockUserSessionService()),
            new MockUserSessionService(),
            clock);
        var members = await service.GetEligibleMembersAsync();
        var (book, availableCopies) = await FindBookWithAvailableCopiesAsync(copies, service);
        var reservation = await service.CreateReservationAsync(members[0].Id, book.Id);
        Assert.Equal(ReservationStatus.ReadyForPickup, reservation.Status);
        Assert.NotEmpty(availableCopies);

        clock.Advance(TimeSpan.FromDays(3).Add(TimeSpan.FromSeconds(1)));
        var expired = await service.GetReservationByIdAsync(reservation.Id);

        Assert.Equal(ReservationStatus.Expired, expired!.Status);
        Assert.NotNull(expired.Copy);
        Assert.Equal(CopyStatus.Available,
            (await copies.GetCopyByIdAsync(reservation.CopyId!.Value))!.Status);
    }

    [Fact]
    public async Task LoanService_BlocksReservedBookAndAllowsItAfterCancellation()
    {
        using var provider = CompositionRoot.Build();
        var reservationService = provider.GetRequiredService<IReservationService>();
        var loanService = provider.GetRequiredService<ILoanService>();
        var copyService = provider.GetRequiredService<ICopyService>();
        var member = (await reservationService.GetEligibleMembersAsync())[0];
        var (reservedMember, book) = await FindReservableBookAsync(provider);

        var reservation = await reservationService.CreateReservationAsync(reservedMember.Id, book.Id);
        var assignedCopyId = reservation.CopyId!.Value;
        Assert.DoesNotContain(await loanService.GetAvailableCopiesAsync(), item => item.Id == assignedCopyId);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            loanService.CreateLoanAsync(member.Id, assignedCopyId, DateTime.Today, DateTime.Today.AddDays(14)));

        await reservationService.CancelReservationAsync(reservation.Id);
        Assert.Contains(await loanService.GetAvailableCopiesAsync(), item => item.Id == assignedCopyId);
        var loan = await loanService.CreateLoanAsync(
            member.Id,
            assignedCopyId,
            DateTime.Today,
            DateTime.Today.AddDays(14));
        Assert.Equal(LoanStatus.Active, loan.Status);
    }

    [Fact]
    public void CompositionRoot_RegistersAndNavigatesToReservationsModule()
    {
        using var provider = CompositionRoot.Build();
        var mainViewModel = provider.GetRequiredService<MainWindowViewModel>();

        mainViewModel.NavigateTo(NavigationSection.Reservations);

        Assert.IsType<ReservationsViewModel>(mainViewModel.CurrentViewModel);
        Assert.NotNull(provider.GetRequiredService<IReservationService>());
        Assert.NotNull(provider.GetRequiredService<IReservationDialogService>());
    }

    private static async Task<(MemberProfile Member, Book Book)> FindReservableBookAsync(
        IServiceProvider provider)
    {
        var service = provider.GetRequiredService<IReservationService>();
        var copies = provider.GetRequiredService<ICopyService>();
        var members = await service.GetEligibleMembersAsync();
        var allCopies = await copies.GetCopiesAsync(new CopyQuery { PageSize = 1000 });

        foreach (var copy in allCopies.Items.Where(item => item.Status == CopyStatus.Available))
        {
            if (await service.HasOutstandingReservationsAsync(copy.BookId))
                continue;
            return (members[0], (await service.GetReservableBooksAsync()).Single(book => book.Id == copy.BookId));
        }

        throw new InvalidOperationException("The mock dataset has no unreserved available copy.");
    }

    private static async Task<(Book Book, IReadOnlyList<BookCopy> Copies)> FindBookWithAvailableCopiesAsync(
        IServiceProvider provider)
    {
        return await FindBookWithAvailableCopiesAsync(
            provider.GetRequiredService<ICopyService>(),
            provider.GetRequiredService<IReservationService>());
    }

    private static async Task<(Book Book, IReadOnlyList<BookCopy> Copies)> FindBookWithAvailableCopiesAsync(
        ICopyService copies,
        IReservationService reservations)
    {
        var bookList = await reservations.GetReservableBooksAsync();
        var allCopies = await copies.GetCopiesAsync(new CopyQuery { PageSize = 1000 });
        foreach (var candidate in allCopies.Items
            .Where(copy => copy.Status == CopyStatus.Available)
            .GroupBy(copy => copy.BookId)
            .OrderBy(group => group.Key))
        {
            if (await reservations.HasOutstandingReservationsAsync(candidate.Key))
                continue;
            var book = bookList.Single(item => item.Id == candidate.Key);
            return (book, candidate.ToArray());
        }

        throw new InvalidOperationException("The mock dataset has no unreserved available copy.");
    }

    private sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan duration) => _now = _now.Add(duration);
    }

    private sealed class StaticUserSessionService(string roleLabel) : IUserSessionService
    {
        public UserSession GetCurrentOperator() => new()
        {
            FullName = "Test Operator",
            RoleLabel = roleLabel,
            Email = "operator@example.org",
            Initials = "TO"
        };
    }
}
