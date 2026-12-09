using System.Windows;
using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using BiblioFlow.Desktop.ViewModels;
using BiblioFlow.Desktop.Views;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.Services;

namespace BiblioFlow.Desktop;

public partial class App : Application
{
    private ServiceProvider? _services;
    private bool _isSigningOut;

    static App()
    {
        var englishCulture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = englishCulture;
        CultureInfo.DefaultThreadCurrentUICulture = englishCulture;
        Thread.CurrentThread.CurrentCulture = englishCulture;
        Thread.CurrentThread.CurrentUICulture = englishCulture;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        try
        {
            var configuration = SupabaseConfiguration.FromEnvironment();
            _services = CompositionRoot.BuildForSupabase(configuration);
        }
        catch (SupabaseConfigurationException exception)
        {
            MessageBox.Show(
                exception.Message,
                "BiblioFlow Desktop Configuration",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
            return;
        }

        var reporter = _services.GetRequiredService<IUserFacingErrorReporter>();
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            reporter.Report(args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
                reporter.Report(exception);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            args.SetObserved();
            reporter.Report(args.Exception);
        };

        try
        {
            var authentication = _services.GetRequiredService<IAuthenticationService>();
            var restoration = await authentication.RestoreSessionAsync();
            if (restoration.Succeeded)
            {
                ShowMainWindow();
            }
            else
            {
                ShowLoginWindow(restoration.ErrorMessage);
            }
        }
        catch (Exception exception)
        {
            reporter.Report(exception, "Could not securely validate the saved sign-in. The application will close.");
            Shutdown(-1);
        }
    }

    private void ShowLoginWindow(string? errorMessage = null)
    {
        var viewModel = _services!.GetRequiredService<LoginViewModel>();
        viewModel.SetInitialMessage(errorMessage);

        var loginWindow = new LoginWindow(viewModel);
        loginWindow.Authenticated += (_, _) => ShowMainWindow(loginWindow);
        MainWindow = loginWindow;
        loginWindow.Show();
    }

    private void ShowMainWindow(LoginWindow? loginWindow = null)
    {
        var viewModel = _services!.GetRequiredService<MainWindowViewModel>();
        var mainWindow = new MainWindow
        {
            DataContext = viewModel
        };
        viewModel.SignOutRequested += OnSignOutRequested;

        MainWindow = mainWindow;
        mainWindow.Show();
        loginWindow?.Close();
        _ = InitializeMainWindowAsync(viewModel);
    }

    private async void OnSignOutRequested(object? sender, EventArgs e)
    {
        if (_isSigningOut)
            return;

        _isSigningOut = true;
        var currentMainWindow = MainWindow as MainWindow;
        if (currentMainWindow is not null)
            currentMainWindow.IsEnabled = false;

        try
        {
            await _services!.GetRequiredService<IAuthenticationService>().SignOutAsync();
            ShowLoginWindow();
            currentMainWindow?.Close();
        }
        catch (Exception exception)
        {
            _services!.GetRequiredService<IUserFacingErrorReporter>().Report(
                exception,
                "Could not securely sign out. The application will close.");
            Shutdown(-1);
        }
        finally
        {
            _isSigningOut = false;
        }
    }

    private async Task InitializeMainWindowAsync(MainWindowViewModel viewModel)
    {
        try
        {
            await viewModel.InitializeAsync();
        }
        catch (Exception exception)
        {
            _services!.GetRequiredService<IUserFacingErrorReporter>().Report(exception);
        }
    }
}
