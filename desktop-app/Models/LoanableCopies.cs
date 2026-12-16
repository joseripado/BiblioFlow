namespace BiblioFlow.Desktop.Models;

/// <summary>
/// Copies that can be loaned right now, plus how many available copies were left out
/// because their book has outstanding reservations (which take priority over new loans).
/// </summary>
public sealed record LoanableCopies(IReadOnlyList<BookCopy> Copies, int HeldForReservationsCount);
