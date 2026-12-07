using System.Collections.ObjectModel;
using System.Windows.Input;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels.Base;

namespace BiblioFlow.Desktop.ViewModels;

public sealed class ReservationEditorViewModel : ObservableObject
{
    private readonly IReservationService _reservationService;
    private readonly IUserFacingErrorReporter _errorReporter;
    private MemberProfile? _selectedMember;
    private Book? _selectedBook;
    private string? _errorMessage;
    private bool _isLoading;
    private bool _isSaving;

    public ReservationEditorViewModel(
        IReservationService reservationService,
        IUserFacingErrorReporter errorReporter)
    {
        _reservationService = reservationService ?? throw new ArgumentNullException(nameof(reservationService));
        _errorReporter = errorReporter ?? throw new ArgumentNullException(nameof(errorReporter));
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => CanSave, _errorReporter);
        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(null));
    }

    public ObservableCollection<MemberProfile> Members { get; } = [];
    public ObservableCollection<Book> Books { get; } = [];
    public Reservation? SavedReservation { get; private set; }
    public event Action<Reservation?>? RequestClose;
    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }
    public bool HasMembers => Members.Count > 0;
    public bool HasBooks => Books.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool CanSave =>
        !IsLoading && !IsSaving && HasMembers && HasBooks &&
        SelectedMember is not null && SelectedBook is not null;

    public MemberProfile? SelectedMember
    {
        get => _selectedMember;
        set
        {
            if (SetProperty(ref _selectedMember, value))
                UpdateCanSave();
        }
    }

    public Book? SelectedBook
    {
        get => _selectedBook;
        set
        {
            if (SetProperty(ref _selectedBook, value))
                UpdateCanSave();
        }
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

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
                UpdateCanSave();
        }
    }

    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (SetProperty(ref _isSaving, value))
                UpdateCanSave();
        }
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var membersTask = _reservationService.GetEligibleMembersAsync();
            var booksTask = _reservationService.GetReservableBooksAsync();
            await Task.WhenAll(membersTask, booksTask);

            Members.Clear();
            foreach (var member in membersTask.Result)
                Members.Add(member);
            Books.Clear();
            foreach (var book in booksTask.Result)
                Books.Add(book);

            OnPropertyChanged(nameof(HasMembers));
            OnPropertyChanged(nameof(HasBooks));
            SelectedMember = Members.FirstOrDefault();
            SelectedBook = Books.FirstOrDefault();
        }
        catch (Exception ex)
        {
            ErrorMessage = "Could not load eligible members and books. Please try again.";
            _errorReporter.Report(ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task SaveAsync()
    {
        ErrorMessage = null;
        if (SelectedMember is null)
        {
            ErrorMessage = "Select an active member account.";
            return;
        }
        if (SelectedBook is null)
        {
            ErrorMessage = "Select a book to reserve.";
            return;
        }

        IsSaving = true;
        try
        {
            SavedReservation = await _reservationService.CreateReservationAsync(
                SelectedMember.Id,
                SelectedBook.Id);
            RequestClose?.Invoke(SavedReservation);
        }
        catch (Exception ex) when (
            ex is ArgumentException or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException)
        {
            ErrorMessage = ex.Message;
        }
        catch (Exception ex)
        {
            _errorReporter.Report(ex);
            ErrorMessage = "Could not create the reservation. Please try again.";
        }
        finally
        {
            IsSaving = false;
        }
    }

    private void UpdateCanSave()
    {
        OnPropertyChanged(nameof(CanSave));
        if (SaveCommand is AsyncRelayCommand command)
            command.NotifyCanExecuteChanged();
    }
}
