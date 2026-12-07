using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.ViewModels;

namespace BiblioFlow.Desktop.Views;

public partial class CatalogView : UserControl
{
    public CatalogView()
    {
        InitializeComponent();
    }

    private void OnBooksDataGridSorting(object sender, DataGridSortingEventArgs e)
    {
        if (DataContext is not CatalogViewModel vm) return;

        e.Handled = true;

        var sortField = e.Column.SortMemberPath switch
        {
            "Title" => BookSortField.Title,
            "Authors" => BookSortField.Authors,
            "Isbn" => BookSortField.Isbn,
            "CategoryName" => BookSortField.CategoryName,
            "Publisher" => BookSortField.Publisher,
            "PublicationYear" => BookSortField.PublicationYear,
            _ => BookSortField.Title
        };

        var nextDirection = e.Column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;

        foreach (var col in BooksDataGrid.Columns)
        {
            col.SortDirection = null;
        }
        e.Column.SortDirection = nextDirection;

        _ = vm.ApplySortingAsync(sortField, nextDirection == ListSortDirection.Descending);
    }

    private void OnBooksDataGridMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not CatalogViewModel vm || vm.SelectedBook is null) return;
        if (e.OriginalSource is System.Windows.DependencyObject source)
        {
            var row = FindAncestor<DataGridRow>(source);
            if (row is null) return;
        }

        vm.ViewRowDetailsCommand.Execute(vm.SelectedBook);
    }

    private static T? FindAncestor<T>(System.Windows.DependencyObject current)
        where T : System.Windows.DependencyObject
    {
        while (current is not null)
        {
            if (current is T match) return match;
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }
        return null;
    }
}
