using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IReservationDialogService
{
    Task<Reservation?> ShowCreateReservationAsync();
    Task ShowReservationDetailsAsync(ReservationListItem reservation);
    Task<bool> ConfirmCancelReservationAsync(ReservationListItem reservation);
}
