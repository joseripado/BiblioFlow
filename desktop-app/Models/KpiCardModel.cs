namespace BiblioFlow.Desktop.Models;

public enum KpiAccent
{
    Primary,
    Success,
    Warning,
    Danger,
    Info,
    Neutral
}

public sealed class KpiCardModel
{
    public required string Title { get; init; }
    public required string Value { get; init; }
    public required string Subtitle { get; init; }
    public required string TrendText { get; init; }
    public required string IconKey { get; init; }
    public KpiAccent Accent { get; init; } = KpiAccent.Primary;
    public NavigationSection? TargetSection { get; init; }
}
