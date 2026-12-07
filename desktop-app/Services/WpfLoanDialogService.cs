using System.Windows;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels;
using BiblioFlow.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BiblioFlow.Desktop.Services;

public sealed class WpfLoanDialogService(
    IServiceProvider serviceProvider,
    IUserFacingErrorReporter errorReporter) : ILoanDialogService
{
    public async Task<Loan?> ShowCreateLoanAsync()
    {
        LoanEditorViewModel? viewModel = null;
        Action<Loan?>? onRequestClose = null;
        try
        {
            viewModel = serviceProvider.GetRequiredService<LoanEditorViewModel>();
            await viewModel.InitializeAsync();
            var dialog = new LoanEditorWindow
            {
                DataContext = viewModel,
                Owner = GetActiveOwner()
            };
            onRequestClose = loan =>
            {
                dialog.DialogResult = loan is not null;
                dialog.Close();
            };
            viewModel.RequestClose += onRequestClose;
            return dialog.ShowDialog() == true ? viewModel.SavedLoan : null;
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "The loan form could not be opened.");
            return null;
        }
        finally
        {
            if (viewModel is not null && onRequestClose is not null)
                viewModel.RequestClose -= onRequestClose;
        }
    }

    public Task<LoanDetailsAction> ShowLoanDetailsAsync(LoanListItem loan)
    {
        ArgumentNullException.ThrowIfNull(loan);
        var viewModel = serviceProvider.GetRequiredService<LoanDetailsViewModel>();
        viewModel.Initialize(loan);
        var dialog = new LoanDetailsWindow
        {
            DataContext = viewModel,
            Owner = GetActiveOwner()
        };
        var action = LoanDetailsAction.Closed;
        void OnRequestClose(LoanDetailsAction requestedAction)
        {
            action = requestedAction;
            dialog.Close();
        }

        viewModel.RequestClose += OnRequestClose;
        try
        {
            dialog.ShowDialog();
            return Task.FromResult(action);
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "Loan details could not be opened.");
            return Task.FromResult(LoanDetailsAction.Closed);
        }
        finally
        {
            viewModel.RequestClose -= OnRequestClose;
        }
    }

    private static Window? GetActiveOwner()
    {
        var main = Application.Current?.MainWindow;
        return main is not null && main.IsLoaded ? main : null;
    }
}
