using System.Windows;
using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using BiblioFlow.Desktop.ViewModels;
using BiblioFlow.Desktop.Views;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop;

public partial class App : Application
{
    private ServiceProvider? _services;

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

        _services = CompositionRoot.Build();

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

        var mainViewModel = _services.GetRequiredService<MainWindowViewModel>();

        var mainWindow = new MainWindow
        {
            DataContext = mainViewModel
        };

        MainWindow = mainWindow;
        mainWindow.Show();

        await mainViewModel.InitializeAsync();
    }
}
