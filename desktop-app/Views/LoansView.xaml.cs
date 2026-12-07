using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.ViewModels;

namespace BiblioFlow.Desktop.Views;

public partial class LoansView : UserControl
{
    public LoansView()
    {
        InitializeComponent();
    }

    private void OnLoansDataGridSorting(object sender, DataGridSortingEventArgs e)
    {
        if (DataContext is not LoansViewModel viewModel)
            return;

        e.Handled = true;
        var field = e.Column.SortMemberPath switch
        {
            "LoanDate" => LoanSortField.LoanDate,
            "DueDate" => LoanSortField.DueDate,
            "Member" => LoanSortField.Member,
            "Status" => LoanSortField.Status,
            _ => LoanSortField.LoanDate
        };
        var descending = e.Column.SortDirection == ListSortDirection.Ascending;
        foreach (var column in LoansDataGrid.Columns)
            column.SortDirection = null;
        e.Column.SortDirection = descending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;
        _ = viewModel.ApplySortingAsync(field, descending);
    }

    private void OnLoansDataGridMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is LoansViewModel viewModel && viewModel.SelectedLoan is not null)
            viewModel.ViewDetailsCommand.Execute(viewModel.SelectedLoan);
    }
}
