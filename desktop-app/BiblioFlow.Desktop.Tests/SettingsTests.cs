using System.IO;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class SettingsTests
{
    [Fact]
    public async Task LocalPreferences_DefaultToDashboardWhenNoFileExists()
    {
        var (directory, path) = CreateTemporaryPath();
        try
        {
            using var service = new LocalApplicationPreferencesService(path);

            var preferences = await service.LoadAsync();

            Assert.Equal(NavigationSection.Dashboard, preferences.StartupSection);
            Assert.False(File.Exists(path));
        }
        finally
        {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public async Task LocalPreferences_PersistAcrossServiceInstances()
    {
        var (directory, path) = CreateTemporaryPath();
        try
        {
            using (var service = new LocalApplicationPreferencesService(path))
            {
                await service.SaveAsync(new ApplicationPreferences
                {
                    StartupSection = NavigationSection.Reports
                });
            }

            using var restartedService = new LocalApplicationPreferencesService(path);
            var preferencesAfterRestart = await restartedService.LoadAsync();

            Assert.Equal(NavigationSection.Reports, preferencesAfterRestart.StartupSection);
        }
        finally
        {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public async Task LocalPreferences_RejectCorruptAndUnsupportedValues()
    {
        var (directory, path) = CreateTemporaryPath();
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(path, "{ not valid json");
            using (var corruptService = new LocalApplicationPreferencesService(path))
                await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => corruptService.LoadAsync());

            await File.WriteAllTextAsync(path, """{"StartupSection":999}""");
            using var invalidService = new LocalApplicationPreferencesService(path);
            await Assert.ThrowsAsync<InvalidDataException>(() => invalidService.LoadAsync());
            await Assert.ThrowsAsync<InvalidDataException>(() => invalidService.SaveAsync(
                new ApplicationPreferences { StartupSection = (NavigationSection)999 }));
        }
        finally
        {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public async Task SettingsViewModel_ShowsLocalProfileAndSavesStartupPreference()
    {
        var (directory, path) = CreateTemporaryPath();
        try
        {
            using var provider = CompositionRoot.Build(path);
            var viewModel = provider.GetRequiredService<SettingsViewModel>();

            await viewModel.InitializeAsync();

            Assert.Equal("Elena Martínez", viewModel.CurrentOperator.FullName);
            Assert.Equal("elena.martinez@biblioflow.org", viewModel.CurrentOperator.Email);
            Assert.Equal(NavigationSection.Dashboard, viewModel.SelectedStartupSection);
            Assert.False(viewModel.CanSavePreferences);

            viewModel.SelectedStartupSection = NavigationSection.Reports;
            Assert.True(viewModel.CanSavePreferences);
            await viewModel.SavePreferencesAsync();

            Assert.False(viewModel.CanSavePreferences);
            Assert.Equal("Preferences saved on this computer.", viewModel.FeedbackMessage);

            using var restartedService = new LocalApplicationPreferencesService(path);
            Assert.Equal(NavigationSection.Reports,
                (await restartedService.LoadAsync()).StartupSection);
        }
        finally
        {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public async Task MainWindow_UsesPersistedStartupSectionAndSettingsNavigationIsRegistered()
    {
        var (directory, path) = CreateTemporaryPath();
        try
        {
            using (var seedService = new LocalApplicationPreferencesService(path))
            {
                await seedService.SaveAsync(new ApplicationPreferences
                {
                    StartupSection = NavigationSection.Reports
                });
            }

            using var provider = CompositionRoot.Build(path);
            var mainViewModel = provider.GetRequiredService<MainWindowViewModel>();

            await mainViewModel.InitializeAsync();
            Assert.Equal(NavigationSection.Reports, mainViewModel.SelectedNavigationItem.Section);

            mainViewModel.NavigateTo(NavigationSection.Settings);
            Assert.IsType<SettingsViewModel>(mainViewModel.CurrentViewModel);
            Assert.NotNull(provider.GetRequiredService<IApplicationPreferencesService>());
        }
        finally
        {
            DeleteTemporaryDirectory(directory);
        }
    }

    private static (string Directory, string Path) CreateTemporaryPath()
    {
        var directory = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "BiblioFlow.SettingsTests",
            Guid.NewGuid().ToString("N"));
        return (directory, System.IO.Path.Combine(directory, "settings.json"));
    }

    private static void DeleteTemporaryDirectory(string directory)
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
