using System.Windows;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels;
using BiblioFlow.Desktop.Views;

namespace BiblioFlow.Desktop.Services;

public sealed class WpfBookDialogService(IUserFacingErrorReporter errorReporter) : IBookDialogService
{
    public Task<Book?> ShowBookEditorAsync(
        Book? bookToEdit,
        IReadOnlyList<Category> categories,
        IBookService bookService)
    {
        var vm = new BookEditorViewModel(bookToEdit, categories, bookService);
        var dialog = new BookEditorWindow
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
            return Task.FromResult(result == true ? vm.SavedBook : null);
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "The book editor could not be opened.");
            return Task.FromResult<Book?>(null);
        }
        finally
        {
            vm.RequestClose -= OnRequestClose;
        }
    }

    public Task<BookDetailsAction> ShowBookDetailsAsync(Book book)
    {
        var vm = new BookDetailsViewModel(book);
        var action = BookDetailsAction.Closed;

        var dialog = new BookDetailsWindow
        {
            DataContext = vm,
            Owner = GetActiveOwner()
        };

        void OnRequestClose(BookDetailsAction requestedAction)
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
            errorReporter.Report(ex, "The book details window could not be opened.");
            return Task.FromResult(BookDetailsAction.Closed);
        }
        finally
        {
            vm.RequestClose -= OnRequestClose;
        }
    }

    public Task<bool> ConfirmDeleteBookAsync(Book book)
    {
        var dialog = new ConfirmDeleteDialog(
            title: "Delete Book from Catalog",
            message: $"Are you sure you want to delete \"{book.Title}\" (ISBN {book.Isbn})?",
            detail: book.TotalCopies > 0
                ? $"This work has {book.TotalCopies} copy/copies associated with the local data."
                : "This action will remove the work from the current catalog.")
        {
            Owner = GetActiveOwner()
        };

        try
        {
            var confirmed = dialog.ShowDialog() == true;
            return Task.FromResult(confirmed);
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
