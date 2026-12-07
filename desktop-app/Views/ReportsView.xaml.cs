using System.ComponentModel;
using System.Windows.Controls;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.ViewModels;

namespace BiblioFlow.Desktop.Views;

public partial class ReportsView : UserControl
{
    public ReportsView()
    {
        InitializeComponent();
    }

    private void OnReportsDataGridSorting(object sender, DataGridSortingEventArgs e)
    {
        if (DataContext is not ReportsViewModel viewModel)
            return;

        var field = e.Column.SortMemberPath switch
        {
            "Name" => ReportSortField.Name,
            "ActivityDate" => ReportSortField.ActivityDate,
            "Status" => ReportSortField.Status,
            "PrimaryValue" => ReportSortField.PrimaryValue,
            "SecondaryValue" => ReportSortField.SecondaryValue,
            _ => ReportSortField.Name
        };
        e.Handled = true;
        var descending = e.Column.SortDirection == ListSortDirection.Ascending;
        foreach (var column in ReportsDataGrid.Columns)
            column.SortDirection = null;
        e.Column.SortDirection = descending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;
        _ = viewModel.ApplySortingAsync(field, descending);
    }
}
