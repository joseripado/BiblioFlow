using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IReservationService
{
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
    Task DispatchPendingReservationsAsync(
        Guid bookId,
        CancellationToken cancellationToken = default);
    Task<bool> HasOutstandingReservationsAsync(
        Guid bookId,
        CancellationToken cancellationToken = default);
}
