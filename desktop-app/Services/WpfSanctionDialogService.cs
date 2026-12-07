using System.Windows;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels;
using BiblioFlow.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BiblioFlow.Desktop.Services;

public sealed class WpfSanctionDialogService(
    IServiceProvider serviceProvider,
    IUserFacingErrorReporter errorReporter) : ISanctionDialogService
{
    public Task ShowSanctionDetailsAsync(SanctionListItem sanction)
    {
        ArgumentNullException.ThrowIfNull(sanction);
        SanctionDetailsViewModel? viewModel = null;
        Action? onRequestClose = null;
        try
        {
            viewModel = serviceProvider.GetRequiredService<SanctionDetailsViewModel>();
            viewModel.Initialize(sanction);
            var dialog = new SanctionDetailsWindow
            {
                DataContext = viewModel,
                Owner = GetActiveOwner()
            };
            onRequestClose = dialog.Close;
            viewModel.RequestClose += onRequestClose;
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "Sanction details could not be opened.");
        }
        finally
        {
            if (viewModel is not null && onRequestClose is not null)
                viewModel.RequestClose -= onRequestClose;
        }

        return Task.CompletedTask;
    }

    private static Window? GetActiveOwner()
    {
        var main = Application.Current?.MainWindow;
        return main is not null && main.IsLoaded ? main : null;
    }
}
