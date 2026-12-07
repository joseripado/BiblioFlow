using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.ViewModels;

namespace BiblioFlow.Desktop.Views;

public partial class CopiesView : UserControl
{
    public CopiesView()
    {
        InitializeComponent();
    }

    private void OnCopiesDataGridSorting(object sender, DataGridSortingEventArgs e)
    {
        if (DataContext is not CopiesViewModel vm)
            return;
        e.Handled = true;
        var field = e.Column.SortMemberPath switch
        {
            "InventoryCode" => CopySortField.InventoryCode,
            "BookTitle" => CopySortField.BookTitle,
            "Isbn" => CopySortField.Isbn,
            "Location" => CopySortField.Location,
            "Status" => CopySortField.Status,
            _ => CopySortField.InventoryCode
        };
        var descending = e.Column.SortDirection == ListSortDirection.Ascending;
        foreach (var column in CopiesDataGrid.Columns)
            column.SortDirection = null;
        e.Column.SortDirection = descending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;
        _ = vm.ApplySortingAsync(field, descending);
    }

    private void OnCopiesDataGridMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is CopiesViewModel vm && vm.SelectedCopy is not null)
            vm.ViewRowDetailsCommand.Execute(vm.SelectedCopy);
    }
}
