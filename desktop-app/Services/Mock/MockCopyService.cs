using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services.Mock;

public sealed class MockCopyService : ICopyService
{
    private readonly IBookService _bookService;
    private readonly List<BookCopy> _copies = [];

    public MockCopyService(IBookService bookService)
    {
        _bookService = bookService ?? throw new ArgumentNullException(nameof(bookService));
        SeedCopiesAsync().GetAwaiter().GetResult();
    }

    public event Action? CopiesChanged;

    public async Task<IReadOnlyList<BookCopy>> GetCopiesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.Yield();
        return _copies.Select(copy => copy.Clone()).ToList();
    }

    public async Task<PagedResult<BookCopy>> GetCopiesAsync(
        CopyQuery query,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(query);
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();

        IEnumerable<BookCopy> filtered = _copies;
        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var term = query.SearchText.Trim();
            filtered = filtered.Where(copy =>
                copy.InventoryCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                copy.BookTitle.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                copy.BookIsbn.Contains(term, StringComparison.OrdinalIgnoreCase));
        }
        if (query.Status.HasValue)
            filtered = filtered.Where(copy => copy.Status == query.Status.Value);
        if (!string.IsNullOrWhiteSpace(query.Location))
            filtered = filtered.Where(copy =>
                copy.Location.Equals(query.Location, StringComparison.OrdinalIgnoreCase));

        IOrderedEnumerable<BookCopy> sorted = (query.SortField, query.SortDescending) switch
        {
            (CopySortField.InventoryCode, false) => filtered.OrderBy(copy => copy.InventoryCode, StringComparer.OrdinalIgnoreCase),
            (CopySortField.InventoryCode, true) => filtered.OrderByDescending(copy => copy.InventoryCode, StringComparer.OrdinalIgnoreCase),
            (CopySortField.BookTitle, false) => filtered.OrderBy(copy => copy.BookTitle, StringComparer.CurrentCultureIgnoreCase),
            (CopySortField.BookTitle, true) => filtered.OrderByDescending(copy => copy.BookTitle, StringComparer.CurrentCultureIgnoreCase),
            (CopySortField.Isbn, false) => filtered.OrderBy(copy => copy.BookIsbn, StringComparer.OrdinalIgnoreCase),
            (CopySortField.Isbn, true) => filtered.OrderByDescending(copy => copy.BookIsbn, StringComparer.OrdinalIgnoreCase),
            (CopySortField.Location, false) => filtered.OrderBy(copy => copy.Location, StringComparer.CurrentCultureIgnoreCase),
            (CopySortField.Location, true) => filtered.OrderByDescending(copy => copy.Location, StringComparer.CurrentCultureIgnoreCase),
            (CopySortField.Status, false) => filtered.OrderBy(copy => copy.Status),
            (CopySortField.Status, true) => filtered.OrderByDescending(copy => copy.Status),
            (CopySortField.UpdatedAt, false) => filtered.OrderBy(copy => copy.UpdatedAt),
            (CopySortField.UpdatedAt, true) => filtered.OrderByDescending(copy => copy.UpdatedAt),
            _ => filtered.OrderBy(copy => copy.InventoryCode, StringComparer.OrdinalIgnoreCase)
        };

        var materialized = sorted.ThenBy(copy => copy.Id).ToList();
        var pageSize = Math.Max(1, query.PageSize);
        var totalCount = materialized.Count;
        var totalPages = totalCount == 0 ? 1 : (int)Math.Ceiling(totalCount / (double)pageSize);
        var currentPage = Math.Clamp(query.Page, 1, totalPages);
        var items = materialized
            .Skip((currentPage - 1) * pageSize)
            .Take(pageSize)
            .Select(copy => copy.Clone())
            .ToList();

        return new PagedResult<BookCopy>
        {
            Items = items,
            TotalCount = totalCount,
            Page = currentPage,
            PageSize = pageSize
        };
    }

    public Task<BookCopy?> GetCopyByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_copies.FirstOrDefault(copy => copy.Id == id)?.Clone());
    }

    public Task<IReadOnlyList<string>> GetLocationsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<string> locations = _copies
            .Select(copy => copy.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(location => location, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return Task.FromResult(locations);
    }

    public async Task<BookCopy> CreateCopyAsync(
        BookCopy copy,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(copy);
        ValidateCopy(copy, null);
        if (copy.Status == CopyStatus.Reserved)
            throw new InvalidOperationException("Copies can only be reserved by an active reservation.");

        var book = await _bookService.GetBookByIdAsync(copy.BookId, cancellationToken)
            ?? throw new ArgumentException("The associated book does not exist.");

        var now = DateTime.Now;
        var created = new BookCopy
        {
            Id = copy.Id == Guid.Empty ? Guid.NewGuid() : copy.Id,
            BookId = copy.BookId,
            InventoryCode = copy.InventoryCode.Trim(),
            Location = copy.Location.Trim(),
            Status = copy.Status,
            HasLoanHistory = copy.HasLoanHistory,
            BookTitle = book.Title,
            BookIsbn = book.Isbn,
            CreatedAt = now,
            UpdatedAt = now
        };
        _copies.Add(created);
        await SynchronizeCatalogCountsAsync(cancellationToken);
        CopiesChanged?.Invoke();
        return created.Clone();
    }

    public async Task<BookCopy> UpdateCopyAsync(
        BookCopy copy,
        CancellationToken cancellationToken = default)
    {
        return await UpdateCopyAsync(copy, cancellationToken, allowReservationTransition: false);
    }

    public async Task<BookCopy> ReserveCopyAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var existing = await GetCopyByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("The selected copy no longer exists.");
        if (existing.Status != CopyStatus.Available)
            throw new InvalidOperationException("Only available copies can be assigned to a reservation.");
        return await UpdateCopyAsync(
            CreateCopyWithStatus(existing, CopyStatus.Reserved),
            cancellationToken,
            allowReservationTransition: true);
    }

    public async Task<BookCopy> ReleaseReservedCopyAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var existing = await GetCopyByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("The selected copy no longer exists.");
        if (existing.Status != CopyStatus.Reserved)
            throw new InvalidOperationException("The selected copy is not reserved.");
        return await UpdateCopyAsync(
            CreateCopyWithStatus(existing, CopyStatus.Available),
            cancellationToken,
            allowReservationTransition: true);
    }

    private async Task<BookCopy> UpdateCopyAsync(
        BookCopy copy,
        CancellationToken cancellationToken,
        bool allowReservationTransition)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(copy);

        var existing = _copies.FirstOrDefault(item => item.Id == copy.Id)
            ?? throw new KeyNotFoundException("The selected copy no longer exists.");
        ValidateCopy(copy, copy.Id);
        if (!allowReservationTransition &&
            (existing.Status == CopyStatus.Reserved && copy.Status != CopyStatus.Reserved ||
             existing.Status != CopyStatus.Reserved && copy.Status == CopyStatus.Reserved))
        {
            throw new InvalidOperationException(
                "Reservation-assigned copies can only change availability through reservation processing.");
        }

        var book = await _bookService.GetBookByIdAsync(copy.BookId, cancellationToken)
            ?? throw new ArgumentException("The associated book does not exist.");

        existing.BookId = copy.BookId;
        existing.InventoryCode = copy.InventoryCode.Trim();
        existing.Location = copy.Location.Trim();
        existing.Status = copy.Status;
        existing.HasLoanHistory |= copy.HasLoanHistory;
        existing.BookTitle = book.Title;
        existing.BookIsbn = book.Isbn;
        existing.UpdatedAt = DateTime.Now;

        await SynchronizeCatalogCountsAsync(cancellationToken);
        CopiesChanged?.Invoke();
        return existing.Clone();
    }

    public async Task DeleteCopyAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var existing = _copies.FirstOrDefault(copy => copy.Id == id)
            ?? throw new KeyNotFoundException("The selected copy no longer exists.");
        if (existing.Status is CopyStatus.OnLoan or CopyStatus.Reserved || existing.HasLoanHistory)
            throw new InvalidOperationException(
                "This copy cannot be deleted while it is on loan, reserved, or has loan history.");

        _copies.Remove(existing);
        await SynchronizeCatalogCountsAsync(cancellationToken);
        CopiesChanged?.Invoke();
    }

    private async Task SeedCopiesAsync()
    {
        var books = await _bookService.GetBooksAsync(new BookQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        });

        var locations = new[] { "Main Floor", "Reference Desk", "Stacks A", "Stacks B", "Periodicals" };
        foreach (var book in books.Items)
        {
            var count = Math.Clamp(book.TotalCopies, 0, 6);
            if (count == 0)
                count = book.Id.GetHashCode() % 3 + 1;

            for (var index = 0; index < count; index++)
            {
                var stableHash = book.Id.GetHashCode() & 0x7FFFFFFF;
                var status = index < book.AvailableCopies
                    ? CopyStatus.Available
                    : index == book.AvailableCopies
                        ? CopyStatus.OnLoan
                        : index == book.AvailableCopies + 1
                            ? CopyStatus.Reserved
                            : CopyStatus.UnderRepair;

                if (index == count - 1 && index > book.AvailableCopies + 1)
                    status = CopyStatus.Withdrawn;

                _copies.Add(new BookCopy
                {
                    Id = Guid.NewGuid(),
                    BookId = book.Id,
                    InventoryCode = $"BF-{(stableHash + index).ToString("D4")}-{(char)('A' + index)}",
                    Location = locations[(stableHash + index) % locations.Length],
                    Status = status,
                    HasLoanHistory = status is CopyStatus.OnLoan or CopyStatus.Reserved,
                    BookTitle = book.Title,
                    BookIsbn = book.Isbn,
                    CreatedAt = DateTime.Now.AddDays(-30 + index),
                    UpdatedAt = DateTime.Now.AddDays(-index)
                });
            }
        }

        await SynchronizeCatalogCountsAsync();
    }

    private void ValidateCopy(BookCopy copy, Guid? excludeId)
    {
        if (string.IsNullOrWhiteSpace(copy.InventoryCode))
            throw new ArgumentException("The inventory code is required.");
        if (string.IsNullOrWhiteSpace(copy.Location))
            throw new ArgumentException("The physical location is required.");
        if (copy.BookId == Guid.Empty)
            throw new ArgumentException("A valid associated book is required.");
        var normalizedCode = copy.InventoryCode.Trim();
        if (_copies.Any(item =>
            item.Id != excludeId &&
            string.Equals(item.InventoryCode, normalizedCode, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(
                $"The inventory code \"{normalizedCode}\" is already in use.");
    }

    private static BookCopy CreateCopyWithStatus(BookCopy copy, CopyStatus status) => new()
    {
        Id = copy.Id,
        BookId = copy.BookId,
        InventoryCode = copy.InventoryCode,
        Location = copy.Location,
        Status = status,
        HasLoanHistory = copy.HasLoanHistory,
        CreatedAt = copy.CreatedAt,
        UpdatedAt = DateTime.Now,
        BookTitle = copy.BookTitle,
        BookIsbn = copy.BookIsbn
    };

    private async Task SynchronizeCatalogCountsAsync(CancellationToken cancellationToken = default)
    {
        var books = await _bookService.GetBooksAsync(new BookQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);

        foreach (var book in books.Items)
        {
            var copies = _copies.Where(copy => copy.BookId == book.Id).ToList();
            var updated = book.Clone();
            updated.TotalCopies = copies.Count;
            updated.AvailableCopies = copies.Count(copy => copy.Status == CopyStatus.Available);
            await _bookService.UpdateBookAsync(updated, cancellationToken);
        }
    }
}
