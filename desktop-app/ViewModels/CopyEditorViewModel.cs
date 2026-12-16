using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;
using System.Globalization;
using System.Windows.Input;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class CopyEditorViewModel : ObservableObject
{
    private readonly ICopyService _copyService;
    private readonly BookCopy? _editingCopy;
    private Book? _selectedBook;
    private string _inventoryCode = string.Empty;
    private string _location = string.Empty;
    private CopyStatus _status = CopyStatus.Available;
    private string? _errorMessage;
    private bool _isSaving;

    public CopyEditorViewModel(
        BookCopy? copyToEdit,
        IReadOnlyList<Book> books,
        ICopyService copyService)
    {
        _editingCopy = copyToEdit;
        _copyService = copyService ?? throw new ArgumentNullException(nameof(copyService));
        Books = books ?? [];
        // On loan and reserved are set only by loans and reservations; they are listed only
        // to display the current status of a copy that already has one.
        var statuses = new List<CopyStatus>
        {
            CopyStatus.Available,
            CopyStatus.UnderRepair,
            CopyStatus.Withdrawn
        };
        if (copyToEdit?.Status is CopyStatus.OnLoan or CopyStatus.Reserved)
            statuses.Add(copyToEdit.Status);
        Statuses = statuses;

        if (copyToEdit is not null)
        {
            _inventoryCode = copyToEdit.InventoryCode;
            _location = copyToEdit.Location;
            _status = copyToEdit.Status;
            _selectedBook = Books.FirstOrDefault(book => book.Id == copyToEdit.BookId);
        }
        else
        {
            _selectedBook = Books.FirstOrDefault();
        }

        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsSaving);
        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(false));
    }

    public IReadOnlyList<Book> Books { get; }
    public IReadOnlyList<CopyStatus> Statuses { get; }
    public bool IsEditMode => _editingCopy is not null;
    public bool IsStatusEditable => _editingCopy?.Status is not (CopyStatus.OnLoan or CopyStatus.Reserved);
    public string DialogTitle => IsEditMode ? "Edit Copy" : "New Copy";
    public string DialogSubtitle => IsEditMode
        ? "Update the inventory code, location or status."
        : "Register a physical copy and associate it with a catalog title.";
    public string SaveButtonText => IsEditMode ? "Save Changes" : "Create Copy";
    public BookCopy? SavedCopy { get; private set; }
    public event Action<bool>? RequestClose;
    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public Book? SelectedBook
    {
        get => _selectedBook;
        set
        {
            if (SetProperty(ref _selectedBook, value))
                ClearError();
        }
    }

    public string InventoryCode
    {
        get => _inventoryCode;
        set
        {
            if (SetProperty(ref _inventoryCode, value))
                ClearError();
        }
    }

    public string Location
    {
        get => _location;
        set
        {
            if (SetProperty(ref _location, value))
                ClearError();
        }
    }

    public CopyStatus Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (SetProperty(ref _isSaving, value) && SaveCommand is AsyncRelayCommand command)
                command.NotifyCanExecuteChanged();
        }
    }

    private async Task SaveAsync()
    {
        ErrorMessage = null;
        if (SelectedBook is null)
        {
            ErrorMessage = "A valid associated book is required.";
            return;
        }
        if (string.IsNullOrWhiteSpace(InventoryCode))
        {
            ErrorMessage = "The inventory code is required.";
            return;
        }
        if (string.IsNullOrWhiteSpace(Location))
        {
            ErrorMessage = "The physical location is required.";
            return;
        }

        try
        {
            IsSaving = true;
            var payload = new BookCopy
            {
                Id = _editingCopy?.Id ?? Guid.Empty,
                BookId = SelectedBook.Id,
                InventoryCode = InventoryCode.Trim(),
                Location = Location.Trim(),
                Status = Status,
                HasLoanHistory = _editingCopy?.HasLoanHistory ?? false,
                CreatedAt = _editingCopy?.CreatedAt ?? DateTime.Now,
                UpdatedAt = DateTime.Now
            };

            SavedCopy = IsEditMode
                ? await _copyService.UpdateCopyAsync(payload)
                : await _copyService.CreateCopyAsync(payload);
            RequestClose?.Invoke(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsSaving = false;
        }
    }

    private void ClearError()
    {
        if (HasError)
            ErrorMessage = null;
    }
}
