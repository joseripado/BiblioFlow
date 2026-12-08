namespace BiblioFlow.Desktop.Models;

public sealed record ApplicationPreferences
{
    public NavigationSection StartupSection { get; init; } = NavigationSection.Dashboard;

    public static ApplicationPreferences Default => new();
}
