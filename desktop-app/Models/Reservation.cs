namespace BiblioFlow.Desktop.Models;

public sealed class Reservation
{
    public Guid Id { get; init; }
    public long QueueSequence { get; init; }
    public Guid MemberId { get; init; }
    public Guid BookId { get; init; }
    public Guid? CopyId { get; set; }
    public DateTimeOffset RequestedAt { get; init; }
    public DateTimeOffset? PickupDeadline { get; set; }
    public ReservationStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }

    public string StatusLabel => Status.ToDisplayLabel();

    /// <summary>
    /// Pending reservations, and ready reservations whose pickup deadline has not passed, can be cancelled.
    /// Completed, cancelled and expired reservations (including lapsed ready ones) cannot.
    /// </summary>
    public bool CanBeCancelled(DateTimeOffset now) =>
        Status == ReservationStatus.Pending || IsReadyWithinDeadline(now);

    /// <summary>Only ready reservations with an assigned copy and an unexpired pickup deadline can be picked up.</summary>
    public bool CanBePickedUp(DateTimeOffset now) => IsReadyWithinDeadline(now) && CopyId.HasValue;

    private bool IsReadyWithinDeadline(DateTimeOffset now) =>
        Status == ReservationStatus.ReadyForPickup && PickupDeadline is { } deadline && deadline > now;

    public Reservation Clone() => new()
    {
        Id = Id,
        QueueSequence = QueueSequence,
        MemberId = MemberId,
        BookId = BookId,
        CopyId = CopyId,
        RequestedAt = RequestedAt,
        PickupDeadline = PickupDeadline,
        Status = Status,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };
}

public sealed class ReservationListItem(
    Reservation reservation,
    MemberProfile member,
    Book book,
    BookCopy? copy,
    int? queuePosition)
{
    private static readonly System.Globalization.CultureInfo EnglishCulture =
        System.Globalization.CultureInfo.GetCultureInfo("en-US");

    public Reservation Reservation { get; } =
        reservation ?? throw new ArgumentNullException(nameof(reservation));
    public MemberProfile Member { get; } =
        member ?? throw new ArgumentNullException(nameof(member));
    public Book Book { get; } = book ?? throw new ArgumentNullException(nameof(book));
    public BookCopy? Copy { get; } = copy;

    public Guid Id => Reservation.Id;
    public Guid MemberId => Reservation.MemberId;
    public Guid BookId => Reservation.BookId;
    public string MemberName => Member.FullName;
    public string MemberEmail => Member.EmailDisplay;
    public string BookTitle => Book.Title;
    public string BookIsbn => Book.Isbn;
    public string InventoryCode => Copy?.InventoryCode ?? "—";
    public DateTimeOffset RequestedAt => Reservation.RequestedAt;
    public DateTimeOffset? PickupDeadline => Reservation.PickupDeadline;
    public ReservationStatus Status => Reservation.Status;
    public string StatusLabel => Reservation.StatusLabel;
    public bool CanCancel => Reservation.CanBeCancelled(DateTimeOffset.UtcNow);
    public bool CanPickup => Reservation.CanBePickedUp(DateTimeOffset.UtcNow);
    public int? QueuePosition => queuePosition;
    public string QueuePositionDisplay => queuePosition is null ? "—" : $"#{queuePosition.Value}";
    public string RequestedAtFormatted => RequestedAt.ToString("MMM d, yyyy h:mm tt", EnglishCulture);
    public string PickupDeadlineFormatted =>
        PickupDeadline?.ToString("MMM d, yyyy h:mm tt", EnglishCulture) ?? "—";
}
