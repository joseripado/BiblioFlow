using System.Net;
using BiblioFlow.Desktop.Dao;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services;

/// <summary>
/// Copy rules (permissions, validation, circulation-managed statuses, error messages) on top of
/// <see cref="ICopyDao"/>, which does the actual Supabase data access.
/// </summary>
public sealed class SupabaseCopyService : ICopyService
{
    private const int FilterBatchSize = 50;

    private const string CirculationManagedStatusMessage =
        "On-loan and reserved statuses are managed by loans and reservations.";
    private const string ChangedWhileEditingMessage =
        "The copy changed while it was being edited. Reload it and try again.";

    private static readonly IReadOnlyDictionary<string, Func<Exception>> UpdateErrors =
        new Dictionary<string, Func<Exception>>(StringComparer.Ordinal)
        {
            ["Copy not found"] = () => new KeyNotFoundException("The selected copy no longer exists."),
            ["Book not found"] = () => new KeyNotFoundException("The selected catalog book no longer exists."),
            ["Copy changed while it was being edited"] = () =>
                new InvalidOperationException(ChangedWhileEditingMessage),
            ["Loan and reservation copy statuses are managed by circulation"] = () =>
                new InvalidOperationException(CirculationManagedStatusMessage),
            ["Copies on loan or reserved cannot change book"] = () =>
                new InvalidOperationException("Copies that are on loan or reserved cannot be moved to another book."),
            ["Copies with reservation history cannot change book"] = () =>
                new InvalidOperationException("Copies with reservation history cannot be moved to another book."),
            ["Inventory code is required"] = () => new ArgumentException("The inventory code is required."),
            ["Copy location is required"] = () => new ArgumentException("The physical location is required.")
        };

    private readonly ICopyDao _copyDao;
    private readonly IUserSessionService _userSessionService;

    public SupabaseCopyService(
        SupabaseDataRestClient dataClient,
        IUserSessionService userSessionService)
        : this(new DaoFactory(dataClient).CreateCopyDao(), userSessionService)
    {
    }

    public SupabaseCopyService(
        ICopyDao copyDao,
        IUserSessionService userSessionService)
    {
        _copyDao = copyDao ?? throw new ArgumentNullException(nameof(copyDao));
        _userSessionService = userSessionService
                              ?? throw new ArgumentNullException(nameof(userSessionService));
    }

    public event Action? CopiesChanged;

    public async Task<IReadOnlyList<BookCopy>> GetCopiesAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        var copies = await _copyDao.GetAllAsync(cancellationToken);
        await ApplyLoanHistoryAsync(copies, cancellationToken);
        return copies;
    }

    public async Task<PagedResult<BookCopy>> GetCopiesAsync(
        CopyQuery query,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        ArgumentNullException.ThrowIfNull(query);

        var page = await _copyDao.GetPageAsync(query, cancellationToken);
        await ApplyLoanHistoryAsync(page.Items, cancellationToken);
        return page;
    }

    public async Task<BookCopy?> GetCopyByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        if (id == Guid.Empty)
            return null;

        var copy = await _copyDao.GetByIdAsync(id, cancellationToken);
        if (copy is not null)
            await ApplyLoanHistoryAsync([copy], cancellationToken);
        return copy;
    }

    public async Task<IReadOnlyList<string>> GetLocationsAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        return await _copyDao.GetLocationsAsync(cancellationToken);
    }

    public async Task<BookCopy> CreateCopyAsync(
        BookCopy copy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(copy);
        EnsureStaff();
        ValidateCopy(copy);
        if (copy.Status is CopyStatus.OnLoan or CopyStatus.Reserved)
            throw new InvalidOperationException(CirculationManagedStatusMessage);

        var rows = await _copyDao.InsertAsync(copy, cancellationToken);
        if (rows.Count != 1)
            throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                "Supabase did not return the created physical copy.");

        CopiesChanged?.Invoke();
        return rows[0];
    }

    public async Task<BookCopy> UpdateCopyAsync(
        BookCopy copy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(copy);
        EnsureStaff();
        if (copy.Id == Guid.Empty)
            throw new ArgumentException("A valid copy ID is required.", nameof(copy));
        ValidateCopy(copy);

        var existing = await GetCopyByIdAsync(copy.Id, cancellationToken)
                       ?? throw new KeyNotFoundException("The selected copy no longer exists.");
        EnsureManualStatusTransitionAllowed(existing.Status, copy.Status);

        // The change is only applied if the copy still has the status this edit started from.
        BookCopy updated;
        try
        {
            updated = await _copyDao.UpdateAsync(copy, existing.Status, cancellationToken);
        }
        catch (SupabaseDataException exception)
        {
            throw SupabaseRecordMapping.MapRpcError(
                exception,
                "Only librarians and administrators can update physical copies.",
                UpdateErrors);
        }

        updated.HasLoanHistory = existing.HasLoanHistory;
        CopiesChanged?.Invoke();
        return updated;
    }

    // In Supabase, copies are reserved and released only by the reservation RPCs
    // (create_reservation, cancel_reservation, pickup_reservation, daily maintenance).
    public Task<BookCopy> ReserveCopyAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        return Task.FromException<BookCopy>(new InvalidOperationException(CirculationManagedStatusMessage));
    }

    public Task<BookCopy> ReleaseReservedCopyAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        return Task.FromException<BookCopy>(new InvalidOperationException(CirculationManagedStatusMessage));
    }

    public async Task DeleteCopyAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureStaff();
        var existing = await GetCopyByIdAsync(id, cancellationToken)
                       ?? throw new KeyNotFoundException("The selected copy no longer exists.");
        if (existing.Status is CopyStatus.OnLoan or CopyStatus.Reserved || existing.HasLoanHistory)
        {
            throw new InvalidOperationException(
                "This copy cannot be deleted while it is on loan, reserved, or has loan history.");
        }

        var deleted = await _copyDao.DeleteAsync(id, cancellationToken);
        if (deleted == 0)
            throw new KeyNotFoundException("The selected copy no longer exists or cannot be deleted.");
        if (deleted != 1)
            throw new SupabaseDataException(
                HttpStatusCode.OK,
                null,
                "Supabase deleted an unexpected number of physical copies.");

        CopiesChanged?.Invoke();
    }

    // A copy with loan history cannot be deleted, so the screens need to know it.
    private async Task ApplyLoanHistoryAsync(
        IReadOnlyList<BookCopy> copies,
        CancellationToken cancellationToken)
    {
        foreach (var copyBatch in copies.Chunk(FilterBatchSize))
        {
            var hasLoans = await _copyDao.GetCopyIdsWithLoansAsync(
                copyBatch.Select(copy => copy.Id).ToArray(),
                cancellationToken);
            foreach (var copy in copyBatch)
                copy.HasLoanHistory = hasLoans.Contains(copy.Id);
        }
    }

    private static void ValidateCopy(BookCopy copy)
    {
        if (copy.BookId == Guid.Empty)
            throw new ArgumentException("A valid associated book is required.");
        if (string.IsNullOrWhiteSpace(copy.InventoryCode))
            throw new ArgumentException("The inventory code is required.");
        if (string.IsNullOrWhiteSpace(copy.Location))
            throw new ArgumentException("The physical location is required.");
        if (!Enum.IsDefined(copy.Status))
            throw new ArgumentException("The selected copy status is not supported.");
    }

    private static void EnsureManualStatusTransitionAllowed(
        CopyStatus currentStatus,
        CopyStatus nextStatus)
    {
        if (currentStatus != nextStatus &&
            (currentStatus is CopyStatus.OnLoan or CopyStatus.Reserved ||
             nextStatus is CopyStatus.OnLoan or CopyStatus.Reserved))
        {
            throw new InvalidOperationException(CirculationManagedStatusMessage);
        }
    }

    private void EnsureStaff()
    {
        if (_userSessionService.GetCurrentOperator().RoleLabel is not ("Librarian" or "Admin"))
        {
            throw new UnauthorizedAccessException(
                "Only librarians and administrators can access physical copy records.");
        }
    }
}
