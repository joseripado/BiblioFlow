namespace BiblioFlow.Desktop.Models;

public sealed class NavigationItem
{
    public required NavigationSection Section { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string IconKey { get; init; }
    public string Group { get; init; } = "Operations";
    public string? BadgeText { get; init; }
}
