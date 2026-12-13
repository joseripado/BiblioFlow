using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services.Mock;

public sealed class MockDashboardService : IDashboardService
{
    private readonly IBookService _bookService;
    private readonly IReservationService _reservationService;

    public MockDashboardService(
        IBookService bookService,
        IReservationService reservationService)
    {
        _bookService = bookService ?? throw new ArgumentNullException(nameof(bookService));
        _reservationService = reservationService ??
            throw new ArgumentNullException(nameof(reservationService));
    }

    public async Task<DashboardData> GetDashboardDataAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var today = DateTime.Today;
        var catalog = await _bookService.GetBooksAsync(new BookQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);

        var catalogCopies = await Task.WhenAll(catalog.Items.Select(
            book => _bookService.GetBookByIdAsync(book.Id, cancellationToken)));
        var physicalCopies = catalogCopies
            .Where(book => book is not null)
            .Sum(book => book!.TotalCopies);
        var availableCopies = catalogCopies
            .Where(book => book is not null)
            .Sum(book => book!.AvailableCopies);
        var reservationItems = await _reservationService.GetReservationsAsync(new ReservationQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        }, cancellationToken);
        var activeReservations = reservationItems.Items
            .Where(item => item.Status is ReservationStatus.Pending or ReservationStatus.ReadyForPickup)
            .ToArray();

        var summary = new DashboardSummary
        {
            TotalBooks = catalog.TotalCount,
            TotalCopies = physicalCopies,
            AvailableCopies = availableCopies,
            ActiveLoans = 486,
            OverdueLoans = 23,
            PendingReservations = activeReservations.Length,
            ReadyReservations = activeReservations.Count(
                item => item.Status == ReservationStatus.ReadyForPickup),
            BooksAddedThisMonth = 18,
            UnderRepairCopies = 14,
            LoansDueToday = 15
        };

        var recentLoans = new List<RecentLoanItem>
        {
            new()
            {
                LoanCode = "PR-24091",
                MemberName = "Lucía Fernández Gómez",
                MemberEmail = "lucia.fernandez@correo.es",
                BookTitle = "El nombre de la rosa",
                InventoryCode = "BF-0184-A",
                LoanDate = today.AddDays(-2),
                DueDate = today.AddDays(12),
                Status = LoanVisualStatus.Active
            },
            new()
            {
                LoanCode = "PR-24088",
                MemberName = "Carlos Navarro Ruiz",
                MemberEmail = "c.navarro@correo.es",
                BookTitle = "Clean Architecture",
                InventoryCode = "BF-0921-B",
                LoanDate = today.AddDays(-17),
                DueDate = today.AddDays(-3),
                Status = LoanVisualStatus.Overdue
            },
            new()
            {
                LoanCode = "PR-24085",
                MemberName = "Marta Solís Herrera",
                MemberEmail = "marta.solis@correo.es",
                BookTitle = "Cien años de soledad",
                InventoryCode = "BF-0042-C",
                LoanDate = today.AddDays(-12),
                DueDate = today.AddDays(2),
                Status = LoanVisualStatus.DueSoon
            },
            new()
            {
                LoanCode = "PR-24083",
                MemberName = "Javier Ortega León",
                MemberEmail = "j.ortega@correo.es",
                BookTitle = "Designing Data-Intensive Applications",
                InventoryCode = "BF-1104-A",
                LoanDate = today.AddDays(-1),
                DueDate = today.AddDays(13),
                Status = LoanVisualStatus.Active
            },
            new()
            {
                LoanCode = "PR-24079",
                MemberName = "Sofía Mendoza Castro",
                MemberEmail = "sofia.mendoza@correo.es",
                BookTitle = "La sombra del viento",
                InventoryCode = "BF-0317-D",
                LoanDate = today.AddDays(-19),
                DueDate = today.AddDays(-5),
                Status = LoanVisualStatus.Overdue
            },
            new()
            {
                LoanCode = "PR-24076",
                MemberName = "Andrés Morales Vega",
                MemberEmail = "andres.morales@correo.es",
                BookTitle = "Sapiens: De animales a dioses",
                InventoryCode = "BF-0519-B",
                LoanDate = today.AddDays(-10),
                DueDate = today.AddDays(4),
                Status = LoanVisualStatus.Active
            },
            new()
            {
                LoanCode = "PR-24074",
                MemberName = "Paula Jiménez Serrano",
                MemberEmail = "paula.jimenez@correo.es",
                BookTitle = "Don Quijote de la Mancha (Ed. Cátedra)",
                InventoryCode = "BF-0011-A",
                LoanDate = today.AddDays(-14),
                DueDate = today,
                Status = LoanVisualStatus.Returned
            },
            new()
            {
                LoanCode = "PR-24071",
                MemberName = "Diego Ramírez Blanco",
                MemberEmail = "diego.ramirez@correo.es",
                BookTitle = "Patrones de diseño (GoF)",
                InventoryCode = "BF-0880-A",
                LoanDate = today.AddDays(-13),
                DueDate = today.AddDays(1),
                Status = LoanVisualStatus.DueSoon
            }
        };

        var notices = new List<LibraryNotice>
        {
            new()
            {
                Title = "23 overdue loans require follow-up",
                Description = "5 copies are more than 5 days late and will generate an automatic sanction when returned.",
                TimestampLabel = "Updated today",
                Severity = NoticeSeverity.Critical,
                ActionLabel = "View Loans",
                TargetSection = NavigationSection.Loans
            },
            new()
            {
                Title = "6 ready reservations are nearing expiration",
                Description = "The 3-day counter pickup deadline expires today before closing.",
                TimestampLabel = "25 min ago",
                Severity = NoticeSeverity.Warning,
                ActionLabel = "Go to Reservations",
                TargetSection = NavigationSection.Reservations
            },
            new()
            {
                Title = "14 copies under repair",
                Description = "A binding batch is pending in the technical room and is temporarily excluded from lending.",
                TimestampLabel = "This week",
                Severity = NoticeSeverity.Info,
                ActionLabel = "View Copies",
                TargetSection = NavigationSection.Copies
            }
        };

        var recentActivities = new List<ActivityLogItem>
        {
            new()
            {
                Title = "Return recorded - BF-0011-A",
                Detail = "Paula Jiménez returned \"Don Quijote de la Mancha\" on time.",
                TimeAgo = "8 min ago",
                Kind = ActivityKind.LoanReturned,
                IconKey = "IconLoans"
            },
            new()
            {
                Title = "Reservation ready for pickup",
                Detail = "Copy BF-0402-B assigned in FIFO order to Álvaro Peña.",
                TimeAgo = "22 min ago",
                Kind = ActivityKind.ReservationReady,
                IconKey = "IconReservations"
            },
            new()
            {
                Title = "New loan issued - PR-24091",
                Detail = "Lucía Fernández checked out \"El nombre de la rosa\" (14 days).",
                TimeAgo = "45 min ago",
                Kind = ActivityKind.LoanCreated,
                IconKey = "IconLoans"
            },
            new()
            {
                Title = "Sanction applied automatically",
                Detail = "4-day overdue return for \"1984\". Account suspended until December 11.",
                TimeAgo = "1 hr ago",
                Kind = ActivityKind.SanctionApplied,
                IconKey = "IconSanctions"
            },
            new()
            {
                Title = "3 physical copies registered",
                Detail = "Codes BF-1420-A/B/C added to Engineering shelving.",
                TimeAgo = "2 hrs ago",
                Kind = ActivityKind.CopyRegistered,
                IconKey = "IconCopies"
            }
        };

        var data = new DashboardData
        {
            Summary = summary,
            RecentLoans = recentLoans,
            Notices = notices,
            RecentActivities = recentActivities,
            LastUpdatedAt = DateTime.Now
        };

        return data;
    }
}
