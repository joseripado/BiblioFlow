using System.Windows.Input;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.ViewModels.Base;

public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    private readonly IUserFacingErrorReporter? _errorReporter;
    private bool _isExecuting;

    public AsyncRelayCommand(
        Func<Task> execute,
        Func<bool>? canExecute = null,
        IUserFacingErrorReporter? errorReporter = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
        _errorReporter = errorReporter;
    }

    public event EventHandler? CanExecuteChanged;

    public bool IsExecuting
    {
        get => _isExecuting;
        private set
        {
            if (_isExecuting == value) return;
            _isExecuting = value;
            NotifyCanExecuteChanged();
        }
    }

    public bool CanExecute(object? parameter)
        => !IsExecuting && (_canExecute?.Invoke() ?? true);

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;

        try
        {
            IsExecuting = true;
            await _execute();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _errorReporter?.Report(ex);
        }
        finally
        {
            IsExecuting = false;
        }
    }

    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class AsyncRelayCommand<T> : ICommand
{
    private readonly Func<T?, Task> _execute;
    private readonly Predicate<T?>? _canExecute;
    private readonly IUserFacingErrorReporter? _errorReporter;
    private bool _isExecuting;

    public AsyncRelayCommand(
        Func<T?, Task> execute,
        Predicate<T?>? canExecute = null,
        IUserFacingErrorReporter? errorReporter = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
        _errorReporter = errorReporter;
    }

    public event EventHandler? CanExecuteChanged;

    public bool IsExecuting
    {
        get => _isExecuting;
        private set
        {
            if (_isExecuting == value) return;
            _isExecuting = value;
            NotifyCanExecuteChanged();
        }
    }

    public bool CanExecute(object? parameter)
    {
        if (IsExecuting) return false;
        if (_canExecute is null) return true;
        return parameter is T typed ? _canExecute(typed) : _canExecute(default);
    }

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;

        T? value = parameter is T typed ? typed : default;
        try
        {
            IsExecuting = true;
            await _execute(value);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _errorReporter?.Report(ex);
        }
        finally
        {
            IsExecuting = false;
        }
    }

    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
