using System.Globalization;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class BookEditorViewModel : ObservableObject
{
    private readonly IBookService _bookService;
    private readonly Book? _editingBook;

    private string _title = string.Empty;
    private string _authors = string.Empty;
    private string _isbn = string.Empty;
    private string _publisher = string.Empty;
    private string _publicationYearText = string.Empty;
    private Category? _selectedCategory;
    private string _language = "es";
    private string _coverImageUrl = string.Empty;
    private string _description = string.Empty;
    private string? _errorMessage;
    private bool _isSaving;

    public BookEditorViewModel(
        Book? bookToEdit,
        IReadOnlyList<Category> categories,
        IBookService bookService)
    {
        _editingBook = bookToEdit;
        _bookService = bookService ?? throw new ArgumentNullException(nameof(bookService));
        Categories = categories ?? [];
        Languages = ["es", "en", "fr", "de", "pt", "it"];

        if (bookToEdit is not null)
        {
            _title = bookToEdit.Title;
            _authors = bookToEdit.Authors;
            _isbn = bookToEdit.Isbn;
            _publisher = bookToEdit.Publisher ?? string.Empty;
            _publicationYearText = bookToEdit.PublicationYear?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            _selectedCategory = Categories.FirstOrDefault(c => c.Id == bookToEdit.CategoryId);
            _language = string.IsNullOrWhiteSpace(bookToEdit.Language) ? "es" : bookToEdit.Language;
            _coverImageUrl = bookToEdit.CoverImageUrl ?? string.Empty;
            _description = bookToEdit.Description ?? string.Empty;
        }
        else
        {
            _selectedCategory = Categories.FirstOrDefault();
        }

        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsSaving);
        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(false));
    }

    public bool IsEditMode => _editingBook is not null;
    public string DialogTitle => IsEditMode ? "Edit Book" : "New Book";
    public string DialogSubtitle => IsEditMode
        ? "Update the bibliographic metadata of the selected work."
        : "Register a new work in the library catalog.";
    public string SaveButtonText => IsEditMode ? "Save Changes" : "Create Book";

    public IReadOnlyList<Category> Categories { get; }
    public IReadOnlyList<string> Languages { get; }

    public Book? SavedBook { get; private set; }
    public event Action<bool>? RequestClose;

    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public string Title
    {
        get => _title;
        set
        {
            if (SetProperty(ref _title, value))
                ClearError();
        }
    }

    public string Authors
    {
        get => _authors;
        set
        {
            if (SetProperty(ref _authors, value))
                ClearError();
        }
    }

    public string Isbn
    {
        get => _isbn;
        set
        {
            if (SetProperty(ref _isbn, value))
                ClearError();
        }
    }

    public string Publisher
    {
        get => _publisher;
        set => SetProperty(ref _publisher, value);
    }

    public string PublicationYearText
    {
        get => _publicationYearText;
        set
        {
            if (SetProperty(ref _publicationYearText, value))
                ClearError();
        }
    }

    public Category? SelectedCategory
    {
        get => _selectedCategory;
        set => SetProperty(ref _selectedCategory, value);
    }

    public string Language
    {
        get => _language;
        set => SetProperty(ref _language, value);
    }

    public string CoverImageUrl
    {
        get => _coverImageUrl;
        set
        {
            if (SetProperty(ref _coverImageUrl, value))
                ClearError();
        }
    }

    public string Description
    {
        get => _description;
        set => SetProperty(ref _description, value);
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
            if (SetProperty(ref _isSaving, value) && SaveCommand is AsyncRelayCommand cmd)
                cmd.NotifyCanExecuteChanged();
        }
    }

    private void ClearError()
    {
        if (HasError) ErrorMessage = null;
    }

    private async Task SaveAsync()
    {
        ErrorMessage = null;

        int? parsedYear = null;
        if (!string.IsNullOrWhiteSpace(PublicationYearText))
        {
            if (!int.TryParse(PublicationYearText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var year))
            {
                ErrorMessage = "The publication year must be a valid integer.";
                return;
            }
            parsedYear = year;
        }

        try
        {
            IsSaving = true;

            var payload = new Book
            {
                Id = _editingBook?.Id ?? Guid.Empty,
                Title = Title,
                Authors = Authors,
                Isbn = Isbn,
                Publisher = Publisher,
                PublicationYear = parsedYear,
                CategoryId = SelectedCategory?.Id,
                CategoryName = SelectedCategory?.Name ?? "Uncategorized",
                Language = string.IsNullOrWhiteSpace(Language) ? "es" : Language.Trim(),
                CoverImageUrl = CoverImageUrl,
                Description = Description,
                TotalCopies = _editingBook?.TotalCopies ?? 0,
                AvailableCopies = _editingBook?.AvailableCopies ?? 0
            };

            SavedBook = IsEditMode
                ? await _bookService.UpdateBookAsync(payload)
                : await _bookService.CreateBookAsync(payload);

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
}
