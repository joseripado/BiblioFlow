using System.Windows;
using BiblioFlow.Desktop.Controls;
using BiblioFlow.Desktop.Views;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class ViewResourceTests
{
    [Fact]
    public void ApplicationResources_AndLoanEditorResources_AreAvailable()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App();
                app.InitializeComponent();

                Assert.IsType<Style>(app.TryFindResource("RowActionButtonStyle"));
                Assert.IsType<Style>(app.TryFindResource("RowDeleteButtonStyle"));

                var loanEditor = new LoanEditorWindow();
                Assert.IsType<BoolToVisibilityConverter>(
                    loanEditor.Resources["InverseBoolToVisConverter"]);

                Assert.IsType<SanctionsView>(new SanctionsView());
                Assert.IsType<ReportsView>(new ReportsView());
                Assert.IsType<SettingsView>(new SettingsView());
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
            throw new InvalidOperationException("Application resources could not be loaded on an STA thread.", failure);
    }
}
