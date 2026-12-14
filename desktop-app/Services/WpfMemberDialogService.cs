using System.Windows;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels;
using BiblioFlow.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BiblioFlow.Desktop.Services;

public sealed class WpfMemberDialogService(
    IServiceProvider serviceProvider,
    IUserFacingErrorReporter errorReporter) : IMemberDialogService
{
    public async Task<bool> ShowMemberDetailsAsync(MemberProfile member)
    {
        ArgumentNullException.ThrowIfNull(member);
        var viewModel = serviceProvider.GetRequiredService<MemberDetailsViewModel>();
        await viewModel.InitializeAsync(member);
        var dialog = new MemberDetailsWindow
        {
            DataContext = viewModel,
            Owner = GetActiveOwner()
        };
        void OnRequestClose() => dialog.Close();

        viewModel.RequestClose += OnRequestClose;
        try
        {
            dialog.ShowDialog();
            return viewModel.RoleChanged;
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "Member details could not be opened.");
            return false;
        }
        finally
        {
            viewModel.RequestClose -= OnRequestClose;
        }
    }

    public Task<MemberProfile?> ShowNewMemberAsync(IMemberService memberService)
    {
        ArgumentNullException.ThrowIfNull(memberService);
        var viewModel = new MemberEditorViewModel(memberService);
        var dialog = new MemberEditorWindow
        {
            DataContext = viewModel,
            Owner = GetActiveOwner()
        };
        void OnRequestClose(bool saved)
        {
            dialog.DialogResult = saved;
            dialog.Close();
        }

        viewModel.RequestClose += OnRequestClose;
        try
        {
            var result = dialog.ShowDialog();
            return Task.FromResult(result == true ? viewModel.CreatedMember : null);
        }
        catch (Exception ex)
        {
            errorReporter.Report(ex, "The new member form could not be opened.");
            return Task.FromResult<MemberProfile?>(null);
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
