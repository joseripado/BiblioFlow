namespace BiblioFlow.Desktop.Models;

public sealed class Category
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }

    public override string ToString() => Name;
}
