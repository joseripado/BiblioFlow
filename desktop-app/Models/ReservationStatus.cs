namespace BiblioFlow.Desktop.Models;

public enum ReservationStatus
{
    Pending,
    ReadyForPickup,
    Completed,
    Expired,
    Cancelled
}

public static class ReservationStatusExtensions
{
    public static string ToDisplayLabel(this ReservationStatus status) => status switch
    {
        ReservationStatus.Pending => "Pending",
        ReservationStatus.ReadyForPickup => "Ready for Pickup",
        ReservationStatus.Completed => "Completed",
        ReservationStatus.Expired => "Expired",
        ReservationStatus.Cancelled => "Cancelled",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
    };
}
