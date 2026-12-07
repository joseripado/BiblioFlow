using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.ViewModels;

namespace BiblioFlow.Desktop.Views;

public partial class MembersView : UserControl
{
    public MembersView()
    {
        InitializeComponent();
    }

    private void OnMembersDataGridSorting(object sender, DataGridSortingEventArgs e)
    {
        if (DataContext is not MembersViewModel viewModel)
            return;

        e.Handled = true;
        var field = e.Column.SortMemberPath switch
        {
            "Id" => MemberSortField.Id,
            "Email" => MemberSortField.Email,
            "Role" => MemberSortField.Role,
            "Status" => MemberSortField.Status,
            "CreatedAt" => MemberSortField.CreatedAt,
            _ => MemberSortField.FullName
        };
        var descending = e.Column.SortDirection == ListSortDirection.Ascending;
        foreach (var column in MembersDataGrid.Columns)
            column.SortDirection = null;
        e.Column.SortDirection = descending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;
        _ = viewModel.ApplySortingAsync(field, descending);
    }

    private void OnMembersDataGridMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MembersViewModel viewModel && viewModel.SelectedMember is not null)
            viewModel.ViewDetailsCommand.Execute(viewModel.SelectedMember);
    }
}
