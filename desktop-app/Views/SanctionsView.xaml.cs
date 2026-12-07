using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.ViewModels;

namespace BiblioFlow.Desktop.Views;

public partial class SanctionsView : UserControl
{
    public SanctionsView()
    {
        InitializeComponent();
    }

    private void OnSanctionsDataGridSorting(object sender, DataGridSortingEventArgs e)
    {
        if (DataContext is not SanctionsViewModel viewModel)
            return;

        e.Handled = true;
        var field = e.Column.SortMemberPath switch
        {
            "Member" => SanctionSortField.Member,
            "StartDate" => SanctionSortField.StartDate,
            "EndDate" => SanctionSortField.EndDate,
            "Status" => SanctionSortField.Status,
            _ => SanctionSortField.StartDate
        };
        var descending = e.Column.SortDirection == ListSortDirection.Ascending;
        foreach (var column in SanctionsDataGrid.Columns)
            column.SortDirection = null;
        e.Column.SortDirection = descending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;
        _ = viewModel.ApplySortingAsync(field, descending);
    }

    private void OnSanctionsDataGridMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is SanctionsViewModel viewModel && viewModel.SelectedSanction is not null)
            viewModel.ViewDetailsCommand.Execute(viewModel.SelectedSanction);
    }
}
