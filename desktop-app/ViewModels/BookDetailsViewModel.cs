using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class BookDetailsViewModel : ObservableObject
{
    public BookDetailsViewModel(Book book)
    {
        Book = book ?? throw new ArgumentNullException(nameof(book));

        EditCommand = new RelayCommand(() => RequestClose?.Invoke(BookDetailsAction.EditRequested));
        CloseCommand = new RelayCommand(() => RequestClose?.Invoke(BookDetailsAction.Closed));
    }

    public Book Book { get; }

    public string CopiesSummary => !Book.HasCompleteCopyCounts
        ? $"{Book.AvailableCopies} available"
        : Book.TotalCopies == 0
            ? "No physical copies registered"
            : $"{Book.AvailableCopies} available of {Book.TotalCopies} copies";

    public string LanguageDisplay => Book.Language.ToUpperInvariant() switch
    {
        "ES" => "Spanish (es)",
        "EN" => "English (en)",
        "FR" => "French (fr)",
        "DE" => "German (de)",
        "PT" => "Portuguese (pt)",
        "IT" => "Italian (it)",
        _ => Book.Language
    };

    public string CreatedAtFormatted => Book.CreatedAt.ToString("MM/dd/yyyy h:mm tt",
        System.Globalization.CultureInfo.GetCultureInfo("en-US"));
    public string UpdatedAtFormatted => Book.UpdatedAt.ToString("MM/dd/yyyy h:mm tt",
        System.Globalization.CultureInfo.GetCultureInfo("en-US"));
    public bool HasCoverUrl => !string.IsNullOrWhiteSpace(Book.CoverImageUrl);

    public ICommand EditCommand { get; }
    public ICommand CloseCommand { get; }

    public event Action<BookDetailsAction>? RequestClose;
}
