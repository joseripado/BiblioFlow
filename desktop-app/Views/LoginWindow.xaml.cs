using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BiblioFlow.Desktop.ViewModels;

namespace BiblioFlow.Desktop.Views;

public partial class LoginWindow : Window
{
    public LoginWindow(LoginViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        viewModel.Authenticated += OnAuthenticated;
    }

    public event EventHandler? Authenticated;

    private async void SignInButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not LoginViewModel viewModel)
            return;

        try
        {
            await viewModel.SignInAsync(PasswordInput.Password);
        }
        finally
        {
            PasswordInput.Clear();
        }
    }

    private void PasswordInput_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;

        e.Handled = true;
        SignInButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is LoginViewModel viewModel)
            viewModel.Authenticated -= OnAuthenticated;
        base.OnClosed(e);
    }

    private void OnAuthenticated(object? sender, EventArgs e) =>
        Authenticated?.Invoke(this, EventArgs.Empty);
}
