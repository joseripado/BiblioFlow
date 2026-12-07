using System.Windows;
using Microsoft.Extensions.Logging;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services;

public sealed class UserFacingErrorReporter : IUserFacingErrorReporter
{
    private readonly ILogger<UserFacingErrorReporter> _logger;

    public UserFacingErrorReporter(ILogger<UserFacingErrorReporter> logger)
    {
        _logger = logger;
    }

    public void Report(Exception exception, string? userMessage = null)
    {
        _logger.LogError(exception, "An unexpected desktop application error occurred.");

        var message = string.IsNullOrWhiteSpace(userMessage)
            ? "An unexpected error occurred. Please try again."
            : userMessage;

        if (Application.Current?.Dispatcher.CheckAccess() == true)
        {
            MessageBox.Show(message, "BiblioFlow", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        else
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
                MessageBox.Show(message, "BiblioFlow", MessageBoxButton.OK, MessageBoxImage.Error));
        }
    }
}
