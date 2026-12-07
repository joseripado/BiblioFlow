using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.ViewModels;

namespace BiblioFlow.Desktop.Views;

public partial class ReservationsView : UserControl
{
    public ReservationsView()
    {
        InitializeComponent();
    }

    private void OnReservationsDataGridSorting(object sender, DataGridSortingEventArgs e)
    {
        if (DataContext is not ReservationsViewModel viewModel)
            return;

        e.Handled = true;
        var field = e.Column.SortMemberPath switch
        {
            "Member" => ReservationSortField.Member,
            "BookTitle" => ReservationSortField.BookTitle,
            "QueueSequence" => ReservationSortField.QueueSequence,
            "RequestedAt" => ReservationSortField.RequestedAt,
            "PickupDeadline" => ReservationSortField.PickupDeadline,
            "Status" => ReservationSortField.Status,
            _ => ReservationSortField.RequestedAt
        };
        var descending = e.Column.SortDirection == ListSortDirection.Ascending;
        foreach (var column in ReservationsDataGrid.Columns)
            column.SortDirection = null;
        e.Column.SortDirection = descending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;
        _ = viewModel.ApplySortingAsync(field, descending);
    }

    private void OnReservationsDataGridMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ReservationsViewModel viewModel && viewModel.SelectedReservation is not null)
            viewModel.ViewDetailsCommand.Execute(viewModel.SelectedReservation);
    }
}
