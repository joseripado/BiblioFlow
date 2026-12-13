using System.IO;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.ViewModels;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class ReservationActionRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    public static TheoryData<ReservationStatus, int?, bool, bool, bool> Cases => new()
    {
        // status, pickup deadline offset in hours (null = none), has copy, can cancel, can pick up
        { ReservationStatus.Pending, null, false, true, false },
        { ReservationStatus.ReadyForPickup, 10, true, true, true },
        { ReservationStatus.ReadyForPickup, -1, true, false, false },
        { ReservationStatus.ReadyForPickup, 10, false, true, false },
        { ReservationStatus.Completed, 10, true, false, false },
        { ReservationStatus.Expired, -1, true, false, false },
        { ReservationStatus.Cancelled, null, false, false, false }
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Reservation_AllowsCancelAndPickupOnlyInSupportedStates(
        ReservationStatus status,
        int? deadlineHours,
        bool hasCopy,
        bool canCancel,
        bool canPickup)
    {
        var reservation = CreateReservation(status, deadlineHours, hasCopy, Now);

        Assert.Equal(canCancel, reservation.CanBeCancelled(Now));
        Assert.Equal(canPickup, reservation.CanBePickedUp(Now));
    }

    [Fact]
    public void ListItem_HidesActionsForCancelledExpiredAndLapsedReservations()
    {
        var now = DateTimeOffset.UtcNow;

        Assert.False(CreateItem(ReservationStatus.Cancelled, null, false, now).CanCancel);
        Assert.False(CreateItem(ReservationStatus.Cancelled, null, false, now).CanPickup);
        Assert.False(CreateItem(ReservationStatus.Expired, -1, true, now).CanCancel);
        Assert.False(CreateItem(ReservationStatus.Expired, -1, true, now).CanPickup);
        Assert.False(CreateItem(ReservationStatus.ReadyForPickup, -1, true, now).CanCancel);
        Assert.False(CreateItem(ReservationStatus.ReadyForPickup, -1, true, now).CanPickup);
        Assert.True(CreateItem(ReservationStatus.Pending, null, false, now).CanCancel);
        Assert.False(CreateItem(ReservationStatus.Pending, null, false, now).CanPickup);
        Assert.True(CreateItem(ReservationStatus.ReadyForPickup, 10, true, now).CanCancel);
        Assert.True(CreateItem(ReservationStatus.ReadyForPickup, 10, true, now).CanPickup);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ViewModelCommands_FollowTheRowRulesAndPickupSupport(bool pickupsSupported)
    {
        var viewModel = new ReservationsViewModel(
            new StubReservationService(pickupsSupported),
            new NoDialogs(),
            new SearchStateService(),
            new SilentErrorReporter());
        var now = DateTimeOffset.UtcNow;
        var pending = CreateItem(ReservationStatus.Pending, null, false, now);
        var ready = CreateItem(ReservationStatus.ReadyForPickup, 10, true, now);
        var lapsed = CreateItem(ReservationStatus.ReadyForPickup, -1, true, now);
        var expired = CreateItem(ReservationStatus.Expired, -1, true, now);
        var cancelled = CreateItem(ReservationStatus.Cancelled, null, false, now);

        Assert.True(viewModel.CancelReservationCommand.CanExecute(pending));
        Assert.True(viewModel.CancelReservationCommand.CanExecute(ready));
        Assert.False(viewModel.CancelReservationCommand.CanExecute(lapsed));
        Assert.False(viewModel.CancelReservationCommand.CanExecute(expired));
        Assert.False(viewModel.CancelReservationCommand.CanExecute(cancelled));

        Assert.Equal(pickupsSupported, viewModel.PickupReservationCommand.CanExecute(ready));
        Assert.False(viewModel.PickupReservationCommand.CanExecute(pending));
        Assert.False(viewModel.PickupReservationCommand.CanExecute(lapsed));
        Assert.False(viewModel.PickupReservationCommand.CanExecute(expired));
        Assert.False(viewModel.PickupReservationCommand.CanExecute(cancelled));
    }

    [Fact]
    public void RowActions_AreHiddenRatherThanOnlyDisabled()
    {
        var xaml = File.ReadAllText(FindProjectFile("Views", "ReservationsView.xaml"));

        Assert.Contains("Visibility=\"{Binding CanCancel, Converter={StaticResource BoolToVisConverter}}\"", xaml);
        Assert.Contains("<Binding Path=\"CanPickup\" />", xaml);
        Assert.Contains("AllTrueToVisibilityConverter", xaml);
    }

    private static Reservation CreateReservation(
        ReservationStatus status,
        int? deadlineHours,
        bool hasCopy,
        DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        QueueSequence = 1,
        MemberId = Guid.NewGuid(),
        BookId = Guid.NewGuid(),
        CopyId = hasCopy ? Guid.NewGuid() : null,
        RequestedAt = now.AddDays(-3),
        PickupDeadline = deadlineHours is { } hours ? now.AddHours(hours) : null,
        Status = status,
        CreatedAt = now.AddDays(-3),
        UpdatedAt = now
    };

    private static ReservationListItem CreateItem(
        ReservationStatus status,
        int? deadlineHours,
        bool hasCopy,
        DateTimeOffset now)
    {
        var reservation = CreateReservation(status, deadlineHours, hasCopy, now);
        return new ReservationListItem(
            reservation,
            new MemberProfile { Id = reservation.MemberId, FullName = "Ana Member", Status = ProfileStatus.Active },
            new Book { Id = reservation.BookId, Title = "Clean Architecture", Isbn = "111" },
            null,
            null);
    }

    private static string FindProjectFile(params string[] relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine([directory.FullName, .. relativePath]);
            if (File.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "BiblioFlow.Desktop.csproj")))
                return candidate;
        }

        throw new FileNotFoundException("Could not locate the desktop project file.", Path.Combine(relativePath));
    }

    private sealed class StubReservationService(bool canProcessPickups) : IReservationService
    {
        public bool CanCreateReservations => true;
        public bool CanProcessPickups => canProcessPickups;

        public Task<PagedResult<ReservationListItem>> GetReservationsAsync(ReservationQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PagedResult<ReservationListItem> { Items = [], TotalCount = 0, Page = 1, PageSize = query.PageSize });
        public Task<ReservationListItem?> GetReservationByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<ReservationListItem?>(null);
        public Task<IReadOnlyList<MemberProfile>> GetEligibleMembersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MemberProfile>>([]);
        public Task<IReadOnlyList<Book>> GetReservableBooksAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Book>>([]);
        public Task<Reservation> CreateReservationAsync(Guid memberId, Guid bookId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<Reservation> CancelReservationAsync(Guid reservationId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<Reservation> PickupReservationAsync(Guid reservationId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task DispatchPendingReservationsAsync(Guid bookId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task<bool> HasOutstandingReservationsAsync(Guid bookId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
    }

    private sealed class NoDialogs : IReservationDialogService
    {
        public Task<Reservation?> ShowCreateReservationAsync() => Task.FromResult<Reservation?>(null);
        public Task ShowReservationDetailsAsync(ReservationListItem reservation) => Task.CompletedTask;
        public Task<bool> ConfirmCancelReservationAsync(ReservationListItem reservation) => Task.FromResult(false);
    }

    private sealed class SilentErrorReporter : IUserFacingErrorReporter
    {
        public void Report(Exception exception, string? userMessage = null)
        {
        }
    }
}
