namespace BiblioFlow.Desktop.ViewModels.Base;

public abstract class ViewModelBase : ObservableObject
{
    private string _title = string.Empty;

    public string Title
    {
        get => _title;
        protected set => SetProperty(ref _title, value);
    }

    public virtual void OnSearchQueryChanged(string query) { }
}
