using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public enum CopyDetailsAction
{
    Closed,
    EditRequested
}

public interface ICopyDialogService
{
    Task<BookCopy?> ShowCopyEditorAsync(
        BookCopy? copyToEdit,
        IReadOnlyList<Book> books,
        ICopyService copyService);
    Task<CopyDetailsAction> ShowCopyDetailsAsync(BookCopy copy);
    Task<bool> ConfirmDeleteCopyAsync(BookCopy copy);
}
