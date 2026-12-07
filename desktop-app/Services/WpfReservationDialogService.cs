using System.Windows;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels;
using BiblioFlow.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BiblioFlow.Desktop.Services;

public sealed class WpfReservationDialogService(
    IServiceProvider serviceProvider,
    IUserFacingErrorReporter errorReporter) : IReservationDialogService
{
    public async Task<Reservation?> ShowCreateReservationAsync()
    {
        ReservationEditorViewModel? viewModel = null;
        Action<Reservation?>? onRequestClose = null;
        try
        {
            viewModel = serviceProvider.GetRequiredService<ReservationEditorViewModel>();
            await viewModel.InitializeAsync();
            var dialog = new ReservationEditorWindow
            {
                DataContext = viewModel,
                Owner = GetActiveOwner()
            };
            onRequestClose = reservation =>
            {
                dialog.DialogResult = reservation is not null;
                dialog.Close();
            };
            viewModel.RequestClose += onRequestClose;
            return dialog.ShowDialog() == true ? viewModel.SavedReservation : null;
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "The reservation form could not be opened.");
            return null;
        }
        finally
        {
            if (viewModel is not null && onRequestClose is not null)
                viewModel.RequestClose -= onRequestClose;
        }
    }

    public Task ShowReservationDetailsAsync(ReservationListItem reservation)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ReservationDetailsViewModel? viewModel = null;
        Action? onRequestClose = null;
        try
        {
            viewModel = serviceProvider.GetRequiredService<ReservationDetailsViewModel>();
            viewModel.Initialize(reservation);
            var dialog = new ReservationDetailsWindow
            {
                DataContext = viewModel,
                Owner = GetActiveOwner()
            };
            onRequestClose = dialog.Close;
            viewModel.RequestClose += onRequestClose;
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "Reservation details could not be opened.");
        }
        finally
        {
            if (viewModel is not null && onRequestClose is not null)
                viewModel.RequestClose -= onRequestClose;
        }

        return Task.CompletedTask;
    }

    public Task<bool> ConfirmCancelReservationAsync(ReservationListItem reservation)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        var dialog = new ConfirmDeleteDialog(
            title: "Cancel Reservation",
            message: $"Are you sure you want to cancel the reservation for \"{reservation.BookTitle}\"?",
            detail: reservation.Status == ReservationStatus.ReadyForPickup
                ? "The assigned copy will be released for the next pending reservation."
                : "This reservation will be removed from the pending queue.",
            confirmButtonText: "Cancel Reservation")
        {
            Owner = GetActiveOwner()
        };
        try
        {
            return Task.FromResult(dialog.ShowDialog() == true);
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "The reservation confirmation could not be opened.");
            return Task.FromResult(false);
        }
    }

    private static Window? GetActiveOwner()
    {
        var main = Application.Current?.MainWindow;
        return main is not null && main.IsLoaded ? main : null;
    }
}
