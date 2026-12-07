using System.Globalization;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class ReservationDetailsViewModel : ObservableObject
{
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");
    private ReservationListItem? _reservation;

    public ReservationListItem Reservation
    {
        get => _reservation ?? throw new InvalidOperationException(
            "Reservation details have not been initialized.");
        private set
        {
            if (SetProperty(ref _reservation, value))
            {
                OnPropertyChanged(nameof(RequestedAtFormatted));
                OnPropertyChanged(nameof(PickupDeadlineFormatted));
                OnPropertyChanged(nameof(QueuePositionDisplay));
                OnPropertyChanged(nameof(AssignedCopyDisplay));
            }
        }
    }

    public string RequestedAtFormatted =>
        Reservation.RequestedAt.ToString("MMMM d, yyyy h:mm tt", EnglishCulture);
    public string PickupDeadlineFormatted =>
        Reservation.PickupDeadline?.ToString("MMMM d, yyyy h:mm tt", EnglishCulture) ?? "Not assigned";
    public string QueuePositionDisplay => Reservation.QueuePositionDisplay;
    public string AssignedCopyDisplay =>
        Reservation.Copy is null
            ? "Not assigned"
            : $"{Reservation.Copy.InventoryCode} - {Reservation.Copy.LocationDisplay}";
    public ICommand CloseCommand { get; }

    public ReservationDetailsViewModel()
    {
        CloseCommand = new RelayCommand(() => RequestClose?.Invoke());
    }

    public event Action? RequestClose;

    public void Initialize(ReservationListItem reservation)
    {
        Reservation = reservation ?? throw new ArgumentNullException(nameof(reservation));
    }
}
