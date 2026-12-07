namespace BiblioFlow.Desktop.Models;

public sealed class ProvisionalModuleInfo
{
    public required NavigationSection Section { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string Description { get; init; }
    public required string IconKey { get; init; }
    public required string PhaseBadge { get; init; }
    public required IReadOnlyList<string> PlannedCapabilities { get; init; }
    public required IReadOnlyList<ProvisionalHighlightItem> QuickStats { get; init; }
    public required string PrimaryActionHint { get; init; }
}

public sealed class ProvisionalHighlightItem
{
    public required string Label { get; init; }
    public required string Value { get; init; }
}
