using System.IO;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Mock;
using BiblioFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class EnvironmentStatusTests
{
    [Fact]
    public void AuthenticatedSupabaseSession_IsReportedAsConnectedWithoutBranchInformation()
    {
        var session = new AuthenticatedUserSessionService();
        session.SetAuthenticatedUser(CreateSession("Librarian"));

        var status = EnvironmentStatus.FromSession(session);

        Assert.Equal(EnvironmentStatusKind.Connected, status.Kind);
        Assert.Equal("Supabase Connected", status.Label);
        Assert.Equal("Signed in as Librarian", status.Detail);
        Assert.DoesNotContain("Not configured", status.Detail);
    }

    [Fact]
    public void SupabaseModeWithoutAValidatedSession_IsReportedAsNotConnected()
    {
        var neverSignedIn = new AuthenticatedUserSessionService();
        var signedOut = new AuthenticatedUserSessionService();
        signedOut.SetAuthenticatedUser(CreateSession("Admin"));
        signedOut.Clear();

        foreach (var session in new[] { neverSignedIn, signedOut })
        {
            var status = EnvironmentStatus.FromSession(session);
            Assert.Equal(EnvironmentStatusKind.Disconnected, status.Kind);
            Assert.Equal("Supabase Not Connected", status.Label);
        }
    }

    [Fact]
    public void MockMode_KeepsTheLocalMockIndicator()
    {
        var status = EnvironmentStatus.FromSession(new MockUserSessionService());

        Assert.Equal(EnvironmentStatusKind.Mock, status.Kind);
        Assert.Equal("Local environment - Mock", status.Label);
        Assert.Equal("Central Library", status.Detail);
    }

    [Fact]
    public void MainWindowViewModel_ExposesTheSessionEnvironmentStatus()
    {
        using var provider = CompositionRoot.Build();

        var mainViewModel = provider.GetRequiredService<MainWindowViewModel>();

        Assert.Equal(EnvironmentStatusKind.Mock, mainViewModel.EnvironmentStatus.Kind);
    }

    [Fact]
    public void MainWindowFooter_BindsToTheEnvironmentStatusInsteadOfFixedText()
    {
        var xaml = File.ReadAllText(FindProjectFile("Views", "MainWindow.xaml"));

        Assert.Contains("{Binding EnvironmentStatus.Label}", xaml);
        Assert.Contains("{Binding EnvironmentStatus.Detail}", xaml);
        Assert.DoesNotContain("LocalMockEnvironment", xaml);
        Assert.DoesNotContain("CurrentOperator.LibraryBranch", xaml);
    }

    private static UserSession CreateSession(string role) => new()
    {
        UserId = Guid.Parse("2fbbd37f-0348-4f85-8fd5-173dcae4e63e"),
        FullName = "Test User",
        RoleLabel = role,
        Email = "test@example.com",
        Initials = "TU",
        Status = ProfileStatus.Active
    };

    private static string FindProjectFile(params string[] relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine([directory.FullName, .. relativePath]);
            if (File.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "BiblioFlow.Desktop.csproj")))
                return candidate;
        }

        throw new FileNotFoundException("Could not locate the desktop project file.", Path.Combine(relativePath));
    }
}
