using System.Windows;

namespace BiblioFlow.Desktop.Views;

public partial class ConfirmDeleteDialog : Window
{
    public ConfirmDeleteDialog(
        string title,
        string message,
        string detail,
        string? confirmButtonText = null)
    {
        InitializeComponent();
        Title = title;
        TitleTextBlock.Text = title;
        MessageTextBlock.Text = message;
        DetailTextBlock.Text = detail;
        if (!string.IsNullOrWhiteSpace(confirmButtonText))
            ConfirmButton.Content = confirmButtonText;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
