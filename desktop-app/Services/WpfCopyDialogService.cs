using System.Windows;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels;
using BiblioFlow.Desktop.Views;

namespace BiblioFlow.Desktop.Services;

public sealed class WpfCopyDialogService(IUserFacingErrorReporter errorReporter) : ICopyDialogService
{
    public Task<BookCopy?> ShowCopyEditorAsync(
        BookCopy? copyToEdit,
        IReadOnlyList<Book> books,
        ICopyService copyService)
    {
        var vm = new CopyEditorViewModel(copyToEdit, books, copyService);
        var dialog = new CopyEditorWindow
        {
            DataContext = vm,
            Owner = GetActiveOwner()
        };
        void OnRequestClose(bool saved)
        {
            dialog.DialogResult = saved;
            dialog.Close();
        }
        vm.RequestClose += OnRequestClose;
        try
        {
            var result = dialog.ShowDialog();
            return Task.FromResult(result == true ? vm.SavedCopy : null);
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "The copy editor could not be opened.");
            return Task.FromResult<BookCopy?>(null);
        }
        finally
        {
            vm.RequestClose -= OnRequestClose;
        }
    }

    public Task<CopyDetailsAction> ShowCopyDetailsAsync(BookCopy copy)
    {
        var vm = new CopyDetailsViewModel(copy);
        var action = CopyDetailsAction.Closed;
        var dialog = new CopyDetailsWindow
        {
            DataContext = vm,
            Owner = GetActiveOwner()
        };
        void OnRequestClose(CopyDetailsAction requestedAction)
        {
            action = requestedAction;
            dialog.Close();
        }
        vm.RequestClose += OnRequestClose;
        try
        {
            dialog.ShowDialog();
            return Task.FromResult(action);
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "The copy details window could not be opened.");
            return Task.FromResult(CopyDetailsAction.Closed);
        }
        finally
        {
            vm.RequestClose -= OnRequestClose;
        }
    }

    public Task<bool> ConfirmDeleteCopyAsync(BookCopy copy)
    {
        var detail = copy.Status == CopyStatus.OnLoan || copy.HasLoanHistory
            ? "This copy has loan history and cannot be deleted."
            : "This action will remove the physical copy and update the catalog counters.";
        var dialog = new ConfirmDeleteDialog(
            title: "Delete Physical Copy",
            message: $"Are you sure you want to delete inventory code \"{copy.InventoryCode}\"?",
            detail: detail)
        {
            Owner = GetActiveOwner()
        };
        try
        {
            return Task.FromResult(dialog.ShowDialog() == true);
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "The confirmation dialog could not be opened.");
            return Task.FromResult(false);
        }
    }

    private static Window? GetActiveOwner()
    {
        var main = Application.Current?.MainWindow;
        return main is not null && main.IsLoaded ? main : null;
    }
}
