using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.Services.Mock;
using BiblioFlow.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class SanctionTests
{
    [Fact]
    public async Task SanctionService_SearchesFiltersSortsPaginatesAndLoadsDetails()
    {
        using var provider = CompositionRoot.Build();
        var service = provider.GetRequiredService<ISanctionService>();

        var all = await service.GetSanctionsAsync(new SanctionQuery { PageSize = 100 });
        Assert.NotEmpty(all.Items);

        var firstPage = await service.GetSanctionsAsync(new SanctionQuery { Page = 1, PageSize = 1 });
        var secondPage = await service.GetSanctionsAsync(new SanctionQuery { Page = 2, PageSize = 1 });
        Assert.NotEqual(firstPage.Items[0].Id, secondPage.Items[0].Id);
        Assert.Equal(all.TotalCount, firstPage.TotalCount);

        var target = all.Items[0];
        foreach (var searchTerm in new[]
                 {
                     target.MemberName,
                     target.BookTitle,
                     target.InventoryCode,
                     target.Reason
                 })
        {
            var search = await service.GetSanctionsAsync(new SanctionQuery
            {
                SearchText = searchTerm,
                PageSize = 100
            });
            Assert.Contains(search.Items, item => item.Id == target.Id);
        }

        var active = await service.GetSanctionsAsync(new SanctionQuery
        {
            Status = SanctionStatus.Active,
            PageSize = 100
        });
        Assert.NotEmpty(active.Items);
        Assert.All(active.Items, item => Assert.Equal(SanctionStatus.Active, item.Status));

        var inDateRange = await service.GetSanctionsAsync(new SanctionQuery
        {
            StartFrom = target.Sanction.StartDate.Date,
            StartThrough = target.Sanction.StartDate.Date,
            PageSize = 100
        });
        Assert.Contains(inDateRange.Items, item => item.Id == target.Id);

        var sorted = await service.GetSanctionsAsync(new SanctionQuery
        {
            SortField = SanctionSortField.EndDate,
            SortDescending = false,
            PageSize = 100
        });
        Assert.True(sorted.Items.Zip(sorted.Items.Skip(1),
            (left, right) => left.Sanction.EndDate <= right.Sanction.EndDate).All(isOrdered => isOrdered));

        var details = await service.GetSanctionByIdAsync(target.Id);
        Assert.NotNull(details);
        Assert.Equal(target.LoanId, details.LoanId);
        Assert.Equal(target.UserId, details.UserId);
    }

    [Fact]
    public async Task SanctionService_RejectsInvalidQueryValues()
    {
        using var provider = CompositionRoot.Build();
        var service = provider.GetRequiredService<ISanctionService>();

        await Assert.ThrowsAsync<ArgumentException>(() => service.GetSanctionsAsync(new SanctionQuery
        {
            StartFrom = DateTime.Today,
            StartThrough = DateTime.Today.AddDays(-1)
        }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.GetSanctionsAsync(new SanctionQuery
        {
            Status = (SanctionStatus)999
        }));
    }

    [Fact]
    public async Task LateReturn_CreatesSanctionAndSynchronizesMemberAndCopy()
    {
        using var provider = CompositionRoot.Build();
        var loanService = (MockLoanService)provider.GetRequiredService<ILoanService>();
        var memberService = provider.GetRequiredService<IMemberService>();
        var copyService = provider.GetRequiredService<ICopyService>();
        var sanctionService = provider.GetRequiredService<ISanctionService>();
        var member = (await loanService.GetEligibleMembersAsync())[0];
        var copy = (await loanService.GetAvailableCopiesAsync())[0];
        var dueDate = DateTime.Now.AddSeconds(-1);
        var loan = await loanService.CreateLoanAsync(
            member.Id,
            copy.Id,
            dueDate.AddDays(-14),
            dueDate);

        var returned = await loanService.RegisterReturnAsync(loan.Id);
        var sanctions = await sanctionService.GetSanctionsAsync(new SanctionQuery
        {
            SearchText = loan.Id.ToString(),
            PageSize = 100
        });
        var sanction = Assert.Single(sanctions.Items);

        Assert.Equal(LoanStatus.Returned, returned.Status);
        Assert.Equal(SanctionStatus.Active, sanction.Status);
        Assert.Equal(member.Id, sanction.UserId);
        Assert.Equal(loan.Id, sanction.LoanId);
        Assert.Equal("Late return: 1 day(s)", sanction.Reason);
        Assert.Equal(TimeSpan.FromDays(1), sanction.Sanction.EndDate - sanction.Sanction.StartDate);
        Assert.Equal(ProfileStatus.Sanctioned,
            (await memberService.GetMemberByIdAsync(member.Id))!.Status);
        Assert.Equal(CopyStatus.Available,
            (await copyService.GetCopyByIdAsync(copy.Id))!.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            loanService.RegisterReturnAsync(loan.Id));
        Assert.Single(provider.GetRequiredService<MockSanctionStore>().GetAll(),
            item => item.LoanId == loan.Id);
    }

    [Fact]
    public async Task OnTimeReturn_DoesNotCreateSanctionOrChangeMemberStatus()
    {
        using var provider = CompositionRoot.Build();
        var loanService = (MockLoanService)provider.GetRequiredService<ILoanService>();
        var memberService = provider.GetRequiredService<IMemberService>();
        var sanctionStore = provider.GetRequiredService<MockSanctionStore>();
        var member = (await loanService.GetEligibleMembersAsync())[0];
        var copy = (await loanService.GetAvailableCopiesAsync())[0];
        var loanDate = DateTime.Now;
        var loan = await loanService.CreateLoanAsync(
            member.Id,
            copy.Id,
            loanDate,
            loanDate.AddDays(14));

        await loanService.RegisterReturnAsync(loan.Id);

        Assert.DoesNotContain(sanctionStore.GetAll(), sanction => sanction.LoanId == loan.Id);
        Assert.Equal(ProfileStatus.Active,
            (await memberService.GetMemberByIdAsync(member.Id))!.Status);
    }

    [Fact]
    public async Task SanctionExpiry_ReactivatesMemberWhenNoActiveSanctionsRemain()
    {
        using var provider = CompositionRoot.Build();
        var loanService = (MockLoanService)provider.GetRequiredService<ILoanService>();
        var memberService = provider.GetRequiredService<IMemberService>();
        var sanctionStore = provider.GetRequiredService<MockSanctionStore>();
        var member = (await loanService.GetEligibleMembersAsync())[0];
        var copy = (await loanService.GetAvailableCopiesAsync())[0];
        var dueDate = DateTime.Now.AddSeconds(-1);
        var loan = await loanService.CreateLoanAsync(
            member.Id,
            copy.Id,
            dueDate.AddDays(-14),
            dueDate);
        await loanService.RegisterReturnAsync(loan.Id);
        var sanction = Assert.Single(sanctionStore.GetAll(), item => item.LoanId == loan.Id);

        var sanctionService = new MockSanctionService(
            loanService,
            memberService,
            provider.GetRequiredService<IUserSessionService>(),
            sanctionStore,
            new FixedTimeProvider(sanction.EndDate.AddTicks(1)));
        var expired = await sanctionService.GetSanctionsAsync(new SanctionQuery
        {
            SearchText = loan.Id.ToString(),
            PageSize = 100
        });

        Assert.Equal(SanctionStatus.Expired, Assert.Single(expired.Items).Status);
        Assert.Equal(ProfileStatus.Active,
            (await memberService.GetMemberByIdAsync(member.Id))!.Status);
    }

    [Fact]
    public async Task ExpiringOneSanction_DoesNotReinstateMemberWithAnotherActiveSanction()
    {
        using var provider = CompositionRoot.Build();
        var loanService = (MockLoanService)provider.GetRequiredService<ILoanService>();
        var memberService = provider.GetRequiredService<IMemberService>();
        var sanctionStore = provider.GetRequiredService<MockSanctionStore>();
        var member = (await loanService.GetEligibleMembersAsync())[0];
        var copies = (await loanService.GetAvailableCopiesAsync()).Take(2).ToArray();
        Assert.Equal(2, copies.Length);

        var firstDueDate = DateTime.Now.AddHours(-25);
        var secondDueDate = DateTime.Now.AddHours(-1);
        var firstLoan = await loanService.CreateLoanAsync(
            member.Id,
            copies[0].Id,
            firstDueDate.AddDays(-14),
            firstDueDate);
        var secondLoan = await loanService.CreateLoanAsync(
            member.Id,
            copies[1].Id,
            secondDueDate.AddDays(-14),
            secondDueDate);
        await loanService.RegisterReturnAsync(firstLoan.Id);
        await loanService.RegisterReturnAsync(secondLoan.Id);

        var sanctions = sanctionStore.GetAll()
            .Where(sanction => sanction.UserId == member.Id)
            .ToArray();
        var firstSanction = Assert.Single(sanctions, item => item.LoanId == firstLoan.Id);
        var secondSanction = Assert.Single(sanctions, item => item.LoanId == secondLoan.Id);
        var sanctionService = new MockSanctionService(
            loanService,
            memberService,
            provider.GetRequiredService<IUserSessionService>(),
            sanctionStore,
            new FixedTimeProvider(secondSanction.EndDate.AddTicks(1)));
        await sanctionService.GetSanctionsAsync(new SanctionQuery { PageSize = 100 });

        Assert.Equal(SanctionStatus.Active,
            sanctionStore.GetAll().Single(item => item.Id == firstSanction.Id).Status);
        Assert.Equal(SanctionStatus.Expired,
            sanctionStore.GetAll().Single(item => item.Id == secondSanction.Id).Status);
        Assert.Equal(ProfileStatus.Sanctioned,
            (await memberService.GetMemberByIdAsync(member.Id))!.Status);
    }

    [Fact]
    public async Task SynchronizingSanctions_DoesNotChangeDeregisteredMemberStatus()
    {
        using var provider = CompositionRoot.Build();
        var memberService = provider.GetRequiredService<IMemberService>();
        var members = await memberService.GetMembersAsync(new MemberQuery { PageSize = 100 });
        var deregistered = Assert.Single(members.Items, member =>
            member.Status == ProfileStatus.Deregistered);

        var afterApply = await memberService.SynchronizeSanctionStatusAsync(
            deregistered.Id,
            hasActiveSanction: true);
        var afterExpiry = await memberService.SynchronizeSanctionStatusAsync(
            deregistered.Id,
            hasActiveSanction: false);

        Assert.Equal(ProfileStatus.Deregistered, afterApply.Status);
        Assert.Equal(ProfileStatus.Deregistered, afterExpiry.Status);
    }

    [Fact]
    public void CompositionRoot_RegistersAndNavigatesToSanctionsModule()
    {
        using var provider = CompositionRoot.Build();
        var mainViewModel = provider.GetRequiredService<MainWindowViewModel>();

        mainViewModel.NavigateTo(NavigationSection.Sanctions);

        Assert.IsType<SanctionsViewModel>(mainViewModel.CurrentViewModel);
        Assert.NotNull(provider.GetRequiredService<ISanctionService>());
        Assert.NotNull(provider.GetRequiredService<ISanctionDialogService>());
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
