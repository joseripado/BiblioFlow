namespace BiblioFlow.Desktop.Services;

using BiblioFlow.Desktop.Services.Interfaces;

public sealed class SearchStateService : ISearchStateService
{
    private string _query = string.Empty;

    public string Query => _query;
    public event EventChangedHandler? Changed;

    public void SetQuery(string query, object? source = null)
    {
        var normalized = query ?? string.Empty;
        if (string.Equals(_query, normalized, StringComparison.Ordinal))
            return;

        _query = normalized;
        Changed?.Invoke(normalized, source);
    }
}
