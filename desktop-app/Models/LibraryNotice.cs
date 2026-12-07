namespace BiblioFlow.Desktop.Models;

public enum NoticeSeverity
{
    Info,
    Warning,
    Critical
}

public sealed class LibraryNotice
{
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string TimestampLabel { get; init; }
    public required NoticeSeverity Severity { get; init; }
    public string ActionLabel { get; init; } = "Review";
    public NavigationSection TargetSection { get; init; } = NavigationSection.Dashboard;

    public string SeverityLabel => Severity switch
    {
        NoticeSeverity.Critical => "Urgent",
        NoticeSeverity.Warning => "Attention",
        _ => "Notice"
    };
}
