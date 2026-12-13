using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.Services.Mock;
using BiblioFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class LoanTests
{
    [Fact]
    public async Task LoanService_SearchesFiltersSortsAndPaginates()
    {
        using var provider = CompositionRoot.Build();
        var service = provider.GetRequiredService<ILoanService>();

        var firstPage = await service.GetLoansAsync(new LoanQuery { Page = 1, PageSize = 5 });
        var secondPage = await service.GetLoansAsync(new LoanQuery { Page = 2, PageSize = 5 });
        var all = await service.GetLoansAsync(new LoanQuery { PageSize = 100 });

        Assert.NotEmpty(firstPage.Items);
        Assert.NotEmpty(secondPage.Items);
        Assert.NotEqual(firstPage.Items[0].Id, secondPage.Items[0].Id);
        Assert.True(firstPage.TotalCount > firstPage.Items.Count);

        var firstLoan = all.Items[0];
        foreach (var searchTerm in new[] { firstLoan.MemberName, firstLoan.BookTitle, firstLoan.InventoryCode })
        {
            var searchResult = await service.GetLoansAsync(new LoanQuery
            {
                SearchText = searchTerm,
                PageSize = 100
            });
            Assert.Contains(searchResult.Items, item => item.Id == firstLoan.Id);
        }

        var overdue = await service.GetLoansAsync(new LoanQuery { OverdueOnly = true, PageSize = 100 });
        Assert.NotEmpty(overdue.Items);
        Assert.All(overdue.Items, item => Assert.Equal(LoanStatus.Overdue, item.Status));

        var active = await service.GetLoansAsync(new LoanQuery
        {
            Status = LoanStatus.Active,
            PageSize = 100
        });
        Assert.All(active.Items, item => Assert.Equal(LoanStatus.Active, item.Status));

        var sorted = await service.GetLoansAsync(new LoanQuery
        {
            SortField = LoanSortField.DueDate,
            SortDescending = false,
            PageSize = 100
        });
        Assert.True(sorted.Items.Zip(sorted.Items.Skip(1),
            (left, right) => left.DueDate <= right.DueDate).All(isOrdered => isOrdered));
    }

    [Fact]
    public async Task LoanService_ValidatesMemberCopyAndDateBeforeCreating()
    {
        using var provider = CompositionRoot.Build();
        var service = provider.GetRequiredService<ILoanService>();
        var memberService = provider.GetRequiredService<IMemberService>();
        var copyService = provider.GetRequiredService<ICopyService>();
        var activeMembers = await service.GetEligibleMembersAsync();
        var allMembers = await memberService.GetMembersAsync(new MemberQuery { PageSize = 100 });
        var availableCopies = await service.GetAvailableCopiesAsync();
        Assert.NotEmpty(activeMembers);
        Assert.True(availableCopies.Count > 1);
        var activeMember = activeMembers[0];
        var copy = availableCopies[0];
        var inactiveMember = allMembers.Items.First(member => member.Status != ProfileStatus.Active);
        var unavailableCopy = availableCopies[1].Clone();
        unavailableCopy.Status = CopyStatus.UnderRepair;
        await copyService.UpdateCopyAsync(unavailableCopy);
        var loanDate = DateTime.Today;
        var dueDate = loanDate.AddDays(14);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            ((MockLoanService)service).CreateLoanAsync(activeMember.Id, copy.Id, dueDate, loanDate));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateLoanAsync(inactiveMember.Id, copy.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateLoanAsync(activeMember.Id, unavailableCopy.Id));
    }

    [Fact]
    public async Task LoanService_CreatesAndReturnsLoanWhilePreservingCopyHistory()
    {
        using var provider = CompositionRoot.Build();
        var service = provider.GetRequiredService<ILoanService>();
        var copyService = provider.GetRequiredService<ICopyService>();
        var member = (await service.GetEligibleMembersAsync())[0];
        var copy = (await service.GetAvailableCopiesAsync())[0];

        var loan = await service.CreateLoanAsync(member.Id, copy.Id);
        Assert.Equal(LoanPolicy.LoanPeriodDays, (loan.DueDate - loan.LoanDate).TotalDays, precision: 3);

        var onLoanCopy = await copyService.GetCopyByIdAsync(copy.Id);
        Assert.NotNull(onLoanCopy);
        Assert.Equal(CopyStatus.OnLoan, onLoanCopy.Status);
        Assert.True(onLoanCopy.HasLoanHistory);
        Assert.Equal(LoanStatus.Active, loan.Status);

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateLoanAsync(member.Id, copy.Id));
        Assert.Contains("active loan", duplicate.Message, StringComparison.OrdinalIgnoreCase);

        var returned = await service.RegisterReturnAsync(loan.Id);
        var availableCopy = await copyService.GetCopyByIdAsync(copy.Id);
        Assert.Equal(LoanStatus.Returned, returned.Status);
        Assert.NotNull(returned.ReturnDate);
        Assert.NotNull(availableCopy);
        Assert.Equal(CopyStatus.Available, availableCopy.Status);
        Assert.True(availableCopy.HasLoanHistory);

        var returnedLoans = await service.GetLoansAsync(new LoanQuery
        {
            Status = LoanStatus.Returned,
            PageSize = 100
        });
        Assert.Contains(returnedLoans.Items, item => item.Id == loan.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RegisterReturnAsync(loan.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => copyService.DeleteCopyAsync(copy.Id));
    }

    [Fact]
    public async Task LoanEditor_SavesSelectedMemberAndCopyAndRefreshesLoanAvailability()
    {
        using var provider = CompositionRoot.Build();
        var service = provider.GetRequiredService<ILoanService>();
        var copyService = provider.GetRequiredService<ICopyService>();
        var errorReporter = new RecordingErrorReporter();
        var viewModel = new LoanEditorViewModel(service, errorReporter);
        await viewModel.InitializeAsync();

        var member = viewModel.Members.Last();
        var copy = viewModel.AvailableCopies.Last();
        viewModel.SelectedMember = member;
        viewModel.SelectedCopy = copy;

        var closed = new TaskCompletionSource<Loan?>(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.RequestClose += closed.SetResult;
        viewModel.SaveCommand.Execute(null);

        var savedLoan = await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(savedLoan);
        Assert.Equal(member.Id, savedLoan.MemberId);
        Assert.Equal(copy.Id, savedLoan.CopyId);
        Assert.Empty(errorReporter.Exceptions);
        Assert.Contains(
            (await service.GetLoansAsync(new LoanQuery { PageSize = 100 })).Items,
            item => item.Id == savedLoan.Id);

        var updatedCopy = await copyService.GetCopyByIdAsync(copy.Id);
        Assert.NotNull(updatedCopy);
        Assert.Equal(CopyStatus.OnLoan, updatedCopy.Status);
        Assert.DoesNotContain(await service.GetAvailableCopiesAsync(), item => item.Id == copy.Id);
    }

    [Fact]
    public async Task LoanEditor_ShowsServerAssignedLoanPeriodInsteadOfEditableDates()
    {
        using var provider = CompositionRoot.Build();
        var service = provider.GetRequiredService<ILoanService>();
        var viewModel = new LoanEditorViewModel(service, new RecordingErrorReporter());
        await viewModel.InitializeAsync();

        Assert.Null(typeof(LoanEditorViewModel).GetProperty("LoanDate"));
        Assert.Null(typeof(LoanEditorViewModel).GetProperty("DueDate"));
        Assert.Contains("14 days", viewModel.LoanPeriodNotice);
        Assert.Equal(
            DateTime.Today.AddDays(LoanPolicy.LoanPeriodDays).ToString("MMMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US")),
            viewModel.DueDatePreview);
    }

    [Fact]
    public async Task MockLoanService_RenewsCurrentLoansUpToTheLimit()
    {
        using var provider = CompositionRoot.Build();
        var service = provider.GetRequiredService<ILoanService>();
        var member = (await service.GetEligibleMembersAsync())[0];
        var copy = (await service.GetAvailableCopiesAsync())[0];
        var loan = await service.CreateLoanAsync(member.Id, copy.Id);

        var first = await service.RenewLoanAsync(loan.Id);
        var second = await service.RenewLoanAsync(loan.Id);

        Assert.Equal(loan.DueDate.AddDays(28), second.DueDate);
        Assert.Equal(2, second.RenewalsCount);
        Assert.Equal(1, first.RenewalsCount);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RenewLoanAsync(loan.Id));
    }

    [Fact]
    public async Task CopiesViewModel_RefreshesWhenLoanMakesCopyUnavailable()
    {
        using var provider = CompositionRoot.Build();
        var copiesViewModel = provider.GetRequiredService<CopiesViewModel>();
        await copiesViewModel.InitializeAsync();

        var loanService = provider.GetRequiredService<ILoanService>();
        var member = (await loanService.GetEligibleMembersAsync())[0];
        var eligibleCopy = (await loanService.GetAvailableCopiesAsync())[0];
        var copy = copiesViewModel.Copies.Single(item => item.Id == eligibleCopy.Id);

        await loanService.CreateLoanAsync(member.Id, copy.Id);

        var timeout = DateTime.UtcNow.AddSeconds(5);
        BookCopy? refreshedCopy;
        do
        {
            refreshedCopy = copiesViewModel.Copies.FirstOrDefault(item => item.Id == copy.Id);
            if (refreshedCopy?.Status == CopyStatus.OnLoan)
                break;
            await Task.Delay(20);
        } while (DateTime.UtcNow < timeout);

        Assert.NotNull(refreshedCopy);
        Assert.Equal(CopyStatus.OnLoan, refreshedCopy.Status);
    }

    [Fact]
    public async Task LoanDialogSetupFailure_IsReportedOnceAsDialogFailure()
    {
        var exception = new InvalidOperationException("Editor resolution failed.");
        var errorReporter = new RecordingErrorReporter();
        var dialogService = new WpfLoanDialogService(
            new FailingServiceProvider(exception),
            errorReporter);

        var result = await dialogService.ShowCreateLoanAsync();

        Assert.Null(result);
        Assert.Same(exception, Assert.Single(errorReporter.Exceptions));
        Assert.Equal("The loan form could not be opened.", Assert.Single(errorReporter.Messages));
    }

    [Fact]
    public void CompositionRoot_RegistersAndNavigatesToLoansModule()
    {
        using var provider = CompositionRoot.Build();
        var mainViewModel = provider.GetRequiredService<MainWindowViewModel>();

        mainViewModel.NavigateTo(NavigationSection.Loans);

        Assert.IsType<LoansViewModel>(mainViewModel.CurrentViewModel);
        Assert.NotNull(provider.GetRequiredService<ILoanService>());
        Assert.NotNull(provider.GetRequiredService<ILoanDialogService>());
    }

    private sealed class RecordingErrorReporter : IUserFacingErrorReporter
    {
        public List<Exception> Exceptions { get; } = [];
        public List<string?> Messages { get; } = [];

        public void Report(Exception exception, string? userMessage = null)
        {
            Exceptions.Add(exception);
            Messages.Add(userMessage);
        }
    }

    private sealed class FailingServiceProvider(Exception exception) : IServiceProvider
    {
        public object? GetService(Type serviceType) => throw exception;
    }
}
