using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public enum BookDetailsAction
{
    Closed,
    EditRequested
}

public interface IBookDialogService
{
    Task<Book?> ShowBookEditorAsync(
        Book? bookToEdit,
        IReadOnlyList<Category> categories,
        IBookService bookService);

    Task<BookDetailsAction> ShowBookDetailsAsync(Book book);

    Task<bool> ConfirmDeleteBookAsync(Book book);
}
