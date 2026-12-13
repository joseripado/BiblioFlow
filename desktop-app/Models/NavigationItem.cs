using System.ComponentModel;

namespace BiblioFlow.Desktop.Models;

public sealed class NavigationItem : INotifyPropertyChanged
{
    private string? _badgeText;

    public required NavigationSection Section { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string IconKey { get; init; }
    public string Group { get; init; } = "Operations";

    /// <summary>Optional sidebar badge; null or empty hides it.</summary>
    public string? BadgeText
    {
        get => _badgeText;
        set
        {
            if (_badgeText == value)
                return;
            _badgeText = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeText)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Creates an independent copy so a window can update its badges without touching shared catalog items.</summary>
    public NavigationItem Clone() => new()
    {
        Section = Section,
        Title = Title,
        Subtitle = Subtitle,
        IconKey = IconKey,
        Group = Group,
        BadgeText = BadgeText
    };
}
