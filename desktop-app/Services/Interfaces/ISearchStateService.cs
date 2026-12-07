namespace BiblioFlow.Desktop.Services.Interfaces;

public interface ISearchStateService
{
    string Query { get; }
    event EventChangedHandler? Changed;
    void SetQuery(string query, object? source = null);
}

public delegate void EventChangedHandler(string query, object? source);
