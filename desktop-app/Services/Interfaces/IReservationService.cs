using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IReservationService
{
    /// <summary>Whether staff can create reservations on behalf of a member with this backend.</summary>
    bool CanCreateReservations { get; }
    /// <summary>Whether ready reservations can be picked up (converted into loans) with this backend.</summary>
    bool CanProcessPickups { get; }
    Task<PagedResult<ReservationListItem>> GetReservationsAsync(
        ReservationQuery query,
        CancellationToken cancellationToken = default);
    Task<ReservationListItem?> GetReservationByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MemberProfile>> GetEligibleMembersAsync(
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Book>> GetReservableBooksAsync(
        CancellationToken cancellationToken = default);
    Task<Reservation> CreateReservationAsync(
        Guid memberId,
        Guid bookId,
        CancellationToken cancellationToken = default);
    Task<Reservation> CancelReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);
    Task<Reservation> PickupReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);
    Task DispatchPendingReservationsAsync(
        Guid bookId,
        CancellationToken cancellationToken = default);
    Task<bool> HasOutstandingReservationsAsync(
        Guid bookId,
        CancellationToken cancellationToken = default);
}
