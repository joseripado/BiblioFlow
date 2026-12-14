using System.Windows;
using BiblioFlow.Desktop.ViewModels;

namespace BiblioFlow.Desktop.Views;

public partial class MemberEditorWindow : Window
{
    public MemberEditorWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => FullNameInput.Focus();
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is MemberEditorViewModel viewModel)
            viewModel.Password = PasswordInput.Password;
    }

    private void OnConfirmPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is MemberEditorViewModel viewModel)
            viewModel.ConfirmPassword = ConfirmPasswordInput.Password;
    }

    protected override void OnClosed(EventArgs e)
    {
        PasswordInput.Clear();
        ConfirmPasswordInput.Clear();
        base.OnClosed(e);
    }
}
