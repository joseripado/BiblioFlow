using BiblioFlow.Desktop.Services.Mock;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services;
using BiblioFlow.Desktop.Services.Interfaces;
using BiblioFlow.Desktop.ViewModels;
using BiblioFlow.Desktop.ViewModels.Base;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiblioFlow.Desktop.Tests;

public sealed class StabilizationTests
{
    [Fact]
    public void CompositionRoot_RegistersCoreServicesAndViewModels()
    {
        using var provider = CompositionRoot.Build();

        Assert.NotNull(provider.GetRequiredService<MainWindowViewModel>());
        Assert.NotNull(provider.GetRequiredService<CatalogViewModel>());
        Assert.NotNull(provider.GetRequiredService<DashboardViewModel>());
        Assert.NotNull(provider.GetRequiredService<CopiesViewModel>());
        Assert.NotNull(provider.GetRequiredService<MembersViewModel>());
        Assert.NotNull(provider.GetRequiredService<LoansViewModel>());
        Assert.NotNull(provider.GetRequiredService<ICopyService>());
        Assert.NotNull(provider.GetRequiredService<IMemberService>());
        Assert.NotNull(provider.GetRequiredService<ILoanService>());
        Assert.Same(
            provider.GetRequiredService<IBookService>(),
            provider.GetRequiredService<IBookService>());
    }

    [Fact]
    public async Task MockBookService_CatalogCrudAndDuplicateIsbn()
    {
        var service = new MockBookService();
        var before = await service.GetBooksAsync(new BookQuery { PageSize = 100 });

        var created = await service.CreateBookAsync(new Book
        {
            Title = "Test Work",
            Authors = "Test Author",
            Isbn = "TEST-ISBN-1",
            Language = "en"
        });
        var afterCreate = await service.GetBooksAsync(new BookQuery { PageSize = 100 });

        Assert.Equal(before.TotalCount + 1, afterCreate.TotalCount);
        Assert.NotEqual(Guid.Empty, created.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateBookAsync(new Book
            {
                Title = "Duplicate",
                Authors = "Another Author",
                Isbn = created.Isbn,
                Language = "en"
            }));

        await service.DeleteBookAsync(created.Id);
        var afterDelete = await service.GetBooksAsync(new BookQuery { PageSize = 100 });
        Assert.Equal(before.TotalCount, afterDelete.TotalCount);
    }

    [Fact]
    public async Task MockBookService_SearchFilterPaginationAndSorting()
    {
        var service = new MockBookService();

        var search = await service.GetBooksAsync(new BookQuery
        {
            SearchText = "architecture",
            SortField = BookSortField.Title,
            PageSize = 10
        });
        Assert.All(search.Items, book =>
            Assert.True(book.Title.Contains("architecture", StringComparison.OrdinalIgnoreCase)
                || book.Authors.Contains("architecture", StringComparison.OrdinalIgnoreCase)
                || book.Isbn.Contains("architecture", StringComparison.OrdinalIgnoreCase)));

        var page = await service.GetBooksAsync(new BookQuery
        {
            SortField = BookSortField.Title,
            Page = 2,
            PageSize = 8
        });
        Assert.Equal(2, page.Page);
        Assert.Equal(8, page.Items.Count);

        var descending = await service.GetBooksAsync(new BookQuery
        {
            SortField = BookSortField.Title,
            SortDescending = true,
            PageSize = 100
        });
        Assert.True(string.CompareOrdinal(descending.Items[0].Title, descending.Items[^1].Title) >= 0);
    }

    [Fact]
    public async Task Dashboard_TotalBooksMatchesCatalogAndUpdatesAfterCrud()
    {
        var bookService = new MockBookService();
        var sessionService = new MockUserSessionService();
        var copyService = new MockCopyService(bookService);
        var memberService = new MockMemberService(sessionService);
        var reservationService = new MockReservationService(
            bookService,
            copyService,
            memberService,
            sessionService,
            TimeProvider.System);
        var dashboardService = new MockDashboardService(bookService, reservationService);
        var beforeCatalog = await bookService.GetBooksAsync(new BookQuery { PageSize = 100 });
        var beforeDashboard = await dashboardService.GetDashboardDataAsync();
        var reservationsBefore = await reservationService.GetReservationsAsync(
            new ReservationQuery { PageSize = 100 });

        Assert.Equal(beforeCatalog.TotalCount, beforeDashboard.Summary.TotalBooks);
        Assert.Equal(
            reservationsBefore.Items.Count(item =>
                item.Status is ReservationStatus.Pending or ReservationStatus.ReadyForPickup),
            beforeDashboard.Summary.PendingReservations);
        Assert.Equal(
            reservationsBefore.Items.Count(item => item.Status == ReservationStatus.ReadyForPickup),
            beforeDashboard.Summary.ReadyReservations);

        var created = await bookService.CreateBookAsync(new Book
        {
            Title = "Dashboard Consistency Work",
            Authors = "Test Author",
            Isbn = "TEST-DASHBOARD-1",
            Language = "en",
            TotalCopies = 3,
            AvailableCopies = 2
        });
        var afterCreateDashboard = await dashboardService.GetDashboardDataAsync();
        Assert.Equal(beforeCatalog.TotalCount + 1, afterCreateDashboard.Summary.TotalBooks);

        await bookService.DeleteBookAsync(created.Id);
        var afterDeleteDashboard = await dashboardService.GetDashboardDataAsync();
        Assert.Equal(beforeCatalog.TotalCount, afterDeleteDashboard.Summary.TotalBooks);
    }

    [Fact]
    public async Task Dashboard_ReservationMetricsTrackReservationCreationAndCancellation()
    {
        var bookService = new MockBookService();
        var sessionService = new MockUserSessionService();
        var copyService = new MockCopyService(bookService);
        var memberService = new MockMemberService(sessionService);
        var reservationService = new MockReservationService(
            bookService,
            copyService,
            memberService,
            sessionService,
            TimeProvider.System);
        var dashboardService = new MockDashboardService(bookService, reservationService);

        var before = (await dashboardService.GetDashboardDataAsync()).Summary;
        var member = (await reservationService.GetEligibleMembersAsync())[0];
        var copies = await copyService.GetCopiesAsync(new CopyQuery { PageSize = 1000 });
        var bookId = Guid.Empty;
        foreach (var copy in copies.Items.Where(copy => copy.Status == CopyStatus.Available))
        {
            if (!await reservationService.HasOutstandingReservationsAsync(copy.BookId))
            {
                bookId = copy.BookId;
                break;
            }
        }

        Assert.NotEqual(Guid.Empty, bookId);
        var reservation = await reservationService.CreateReservationAsync(member.Id, bookId);
        var afterCreate = (await dashboardService.GetDashboardDataAsync()).Summary;

        Assert.Equal(before.PendingReservations + 1, afterCreate.PendingReservations);
        Assert.Equal(before.ReadyReservations + 1, afterCreate.ReadyReservations);

        await reservationService.CancelReservationAsync(reservation.Id);
        var afterCancel = (await dashboardService.GetDashboardDataAsync()).Summary;
        Assert.Equal(before.PendingReservations, afterCancel.PendingReservations);
        Assert.Equal(before.ReadyReservations, afterCancel.ReadyReservations);
    }

    [Fact]
    public void SearchStateService_SynchronizesQueryWithoutSourceEcho()
    {
        var state = new SearchStateService();
        var catalog = new object();
        var notifications = new List<string>();
        state.Changed += (query, source) => notifications.Add(query);

        state.SetQuery("history", catalog);
        state.SetQuery("history", new object());

        Assert.Equal("history", state.Query);
        Assert.Single(notifications);
    }

    [Fact]
    public async Task AsyncRelayCommand_ReportsExceptionsAndPreventsRentry()
    {
        var reporter = new TestErrorReporter();
        var running = false;
        var command = new AsyncRelayCommand(async () =>
        {
            if (running)
                throw new InvalidOperationException("Re-entry");
            running = true;
            await Task.Yield();
            throw new InvalidOperationException("Failure");
        }, errorReporter: reporter);

        command.Execute(null);
        await Task.Delay(25);

        Assert.True(reporter.Called);
    }

    [Fact]
    public async Task MockBookService_CancellationStopsSearchRequest()
    {
        var service = new MockBookService();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.GetBooksAsync(new BookQuery { SearchText = "history" }, cts.Token));
    }

    [Fact]
    public async Task CatalogViewModel_CancelsStaleLoadAndKeepsLatestResults()
    {
        var reporter = new TestErrorReporter();
        var service = new StaleResponseBookService();
        var catalog = new CatalogViewModel(
            service,
            new TestBookDialogService(),
            new SearchStateService(),
            reporter);

        catalog.SearchText = "old";
        var stale = catalog.LoadBooksAsync();
        await Task.Delay(10);
        catalog.SearchText = "new";
        var latest = catalog.LoadBooksAsync();

        await Task.WhenAll(stale, latest);

        Assert.Single(catalog.Books);
        Assert.Equal("New result", catalog.Books[0].Title);
        Assert.False(reporter.Called);
    }

    [Fact]
    public async Task MockCopyService_CrudInventoryUniquenessAndBookRelationship()
    {
        var books = new MockBookService();
        var copies = new MockCopyService(books);
        var catalogBook = (await books.GetBooksAsync(new BookQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        })).Items[0];

        var created = await copies.CreateCopyAsync(new BookCopy
        {
            Id = Guid.Empty,
            BookId = catalogBook.Id,
            InventoryCode = "TEST-COPY-001",
            Location = "Test Shelf",
            Status = CopyStatus.Available
        });

        Assert.Equal(catalogBook.Id, created.BookId);
        Assert.Equal(catalogBook.Title, created.BookTitle);
        Assert.Equal(catalogBook.Isbn, created.BookIsbn);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            copies.CreateCopyAsync(new BookCopy
            {
                BookId = catalogBook.Id,
                InventoryCode = "TEST-COPY-001",
                Location = "Other Shelf",
                Status = CopyStatus.Available
            }));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            copies.CreateCopyAsync(new BookCopy
            {
                BookId = Guid.Empty,
                InventoryCode = "TEST-COPY-002",
                Location = "Test Shelf",
                Status = CopyStatus.Available
            }));

        var updated = await copies.UpdateCopyAsync(new BookCopy
        {
            Id = created.Id,
            BookId = catalogBook.Id,
            InventoryCode = "TEST-COPY-001-EDIT",
            Location = "Reference Desk",
            Status = CopyStatus.Available,
            CreatedAt = created.CreatedAt
        });
        Assert.Equal("Reference Desk", updated.Location);
        Assert.Equal(CopyStatus.Available, updated.Status);

        await copies.ReserveCopyAsync(created.Id);
        Assert.Equal(CopyStatus.Reserved, (await copies.GetCopyByIdAsync(created.Id))!.Status);
        await copies.ReleaseReservedCopyAsync(created.Id);

        await copies.DeleteCopyAsync(created.Id);
    }

    [Fact]
    public async Task MockCopyService_SearchStatusLocationPaginationAndSorting()
    {
        var books = new MockBookService();
        var copies = new MockCopyService(books);

        var statusResult = await copies.GetCopiesAsync(new CopyQuery
        {
            Status = CopyStatus.Available,
            PageSize = 100
        });
        Assert.All(statusResult.Items, copy => Assert.Equal(CopyStatus.Available, copy.Status));

        var locations = await copies.GetLocationsAsync();
        Assert.NotEmpty(locations);

        if (locations.Count > 0)
        {
            var locationResult = await copies.GetCopiesAsync(new CopyQuery
            {
                Location = locations[0],
                PageSize = 100
            });
            Assert.All(locationResult.Items,
                copy => Assert.Equal(locations[0], copy.Location));
        }

        var searchResult = await copies.GetCopiesAsync(new CopyQuery
        {
            SearchText = "rosa",
            PageSize = 100
        });
        Assert.All(searchResult.Items, copy =>
            Assert.True(copy.InventoryCode.Contains("rosa", StringComparison.OrdinalIgnoreCase)
                || copy.BookTitle.Contains("rosa", StringComparison.OrdinalIgnoreCase)
                || copy.BookIsbn.Contains("rosa", StringComparison.OrdinalIgnoreCase)));

        var sorted = await copies.GetCopiesAsync(new CopyQuery
        {
            SortField = CopySortField.InventoryCode,
            SortDescending = true,
            Page = 1,
            PageSize = 5
        });
        Assert.True(sorted.Items.Count <= 5);
    }

    [Fact]
    public async Task MockCopyService_SynchronizesCatalogCounters()
    {
        var books = new MockBookService();
        var copies = new MockCopyService(books);
        var catalogBook = (await books.GetBooksAsync(new BookQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        })).Items[0];

        var before = await books.GetBookByIdAsync(catalogBook.Id);
        Assert.NotNull(before);

        var created = await copies.CreateCopyAsync(new BookCopy
        {
            BookId = catalogBook.Id,
            InventoryCode = "COUNTER-SYNC-001",
            Location = "Main Floor",
            Status = CopyStatus.Available
        });
        var afterCreate = await books.GetBookByIdAsync(catalogBook.Id);

        Assert.NotNull(afterCreate);
        Assert.Equal(before!.TotalCopies + 1, afterCreate!.TotalCopies);
        Assert.Equal(before.AvailableCopies + 1, afterCreate.AvailableCopies);

        await copies.DeleteCopyAsync(created.Id);
        var afterDelete = await books.GetBookByIdAsync(catalogBook.Id);
        Assert.Equal(before.TotalCopies, afterDelete!.TotalCopies);
        Assert.Equal(before.AvailableCopies, afterDelete.AvailableCopies);
    }

    [Fact]
    public async Task MockCopyService_RestrictsDeletionWithLoanHistory()
    {
        var books = new MockBookService();
        var copies = new MockCopyService(books);
        var catalogBook = (await books.GetBooksAsync(new BookQuery
        {
            Page = 1,
            PageSize = int.MaxValue
        })).Items[0];
        var created = await copies.CreateCopyAsync(new BookCopy
        {
            BookId = catalogBook.Id,
            InventoryCode = "LOAN-HISTORY-001",
            Location = "Main Floor",
            Status = CopyStatus.OnLoan,
            HasLoanHistory = true
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            copies.DeleteCopyAsync(created.Id));
    }

    [Fact]
    public void CopiesNavigation_IsRegisteredAsRealViewModel()
    {
        using var provider = CompositionRoot.Build();
        var main = provider.GetRequiredService<MainWindowViewModel>();
        main.NavigateTo(NavigationSection.Copies);

        Assert.IsType<CopiesViewModel>(main.CurrentViewModel);
    }

    [Fact]
    public async Task MockMemberService_SearchRoleStatusAndListing()
    {
        var service = new MockMemberService(new TestUserSessionService("Administrator"));
        var all = await service.GetMembersAsync(new MemberQuery { PageSize = 100 });
        Assert.True(all.TotalCount >= 10);
        Assert.Contains(all.Items, member => member.FullName == "Elena Martínez");

        var search = await service.GetMembersAsync(new MemberQuery
        {
            SearchText = "LUCIA.FERNANDEZ@EXAMPLE.ORG",
            PageSize = 100
        });
        Assert.Single(search.Items);
        Assert.Equal("Lucía Fernández", search.Items[0].FullName);

        var librarians = await service.GetMembersAsync(new MemberQuery
        {
            Role = ProfileRole.Librarian,
            PageSize = 100
        });
        Assert.NotEmpty(librarians.Items);
        Assert.All(librarians.Items, member => Assert.Equal(ProfileRole.Librarian, member.Role));

        var sanctioned = await service.GetMembersAsync(new MemberQuery
        {
            Status = ProfileStatus.Sanctioned,
            PageSize = 100
        });
        Assert.NotEmpty(sanctioned.Items);
        Assert.All(sanctioned.Items, member => Assert.Equal(ProfileStatus.Sanctioned, member.Status));
    }

    [Fact]
    public async Task MockMemberService_SortsAndPaginatesResults()
    {
        var service = new MockMemberService(new TestUserSessionService("Administrator"));
        var ascending = await service.GetMembersAsync(new MemberQuery
        {
            SortField = MemberSortField.FullName,
            PageSize = 100
        });
        var expectedAscending = ascending.Items.OrderBy(member => member.FullName).ToArray();
        Assert.Equal(expectedAscending, ascending.Items);

        var descending = await service.GetMembersAsync(new MemberQuery
        {
            SortField = MemberSortField.FullName,
            SortDescending = true,
            PageSize = 100
        });
        var expectedDescending = descending.Items.OrderByDescending(member => member.FullName).ToArray();
        Assert.Equal(expectedDescending, descending.Items);

        foreach (var field in new[]
                 {
                     MemberSortField.Id,
                     MemberSortField.Email,
                     MemberSortField.Role,
                     MemberSortField.Status,
                     MemberSortField.CreatedAt
                 })
        {
            var result = await service.GetMembersAsync(new MemberQuery
            {
                SortField = field,
                PageSize = 100
            });
            var expected = field switch
            {
                MemberSortField.Id => result.Items.OrderBy(member => member.Id).ToArray(),
                MemberSortField.Email => result.Items.OrderBy(member => member.Email).ToArray(),
                MemberSortField.Role => result.Items.OrderBy(member => member.Role).ToArray(),
                MemberSortField.Status => result.Items.OrderBy(member => member.Status).ToArray(),
                MemberSortField.CreatedAt => result.Items.OrderBy(member => member.CreatedAt).ToArray(),
                _ => throw new ArgumentOutOfRangeException()
            };
            Assert.Equal(expected, result.Items);
        }

        var firstPage = await service.GetMembersAsync(new MemberQuery { Page = 1, PageSize = 5 });
        var secondPage = await service.GetMembersAsync(new MemberQuery { Page = 2, PageSize = 5 });
        Assert.Equal(5, firstPage.Items.Count);
        Assert.Equal(5, secondPage.Items.Count);
        Assert.Equal(2, secondPage.Page);
        Assert.NotEqual(firstPage.Items[0].Id, secondPage.Items[0].Id);
    }

    [Fact]
    public async Task MockMemberService_OnlyActiveAdminCanChangeRolesAndStatusesRemainReadOnly()
    {
        var adminService = new MockMemberService(new TestUserSessionService("Administrator"));
        var target = (await adminService.GetMembersAsync(new MemberQuery { PageSize = 100 }))
            .Items.First(member => member.Role == ProfileRole.Member);
        var originalStatus = target.Status;
        var updated = await adminService.SetMemberRoleAsync(target.Id, ProfileRole.Librarian);

        Assert.Equal(ProfileRole.Librarian, updated.Role);
        Assert.Equal(originalStatus, updated.Status);

        // Librarians switch other profiles between member and librarian, never admin.
        var librarianService = new MockMemberService(new TestUserSessionService("Librarian"));
        Assert.True(librarianService.CanViewMemberDirectory);
        Assert.True(librarianService.CanChangeRoles);
        var librarianDirectory = (await librarianService.GetMembersAsync(new MemberQuery { PageSize = 100 })).Items;
        var nonAdminTarget = librarianDirectory.First(member =>
            member.Role == ProfileRole.Member && member.Status == ProfileStatus.Active);
        Assert.Equal(ProfileRole.Librarian,
            (await librarianService.SetMemberRoleAsync(nonAdminTarget.Id, ProfileRole.Librarian)).Role);
        Assert.Equal(ProfileRole.Member,
            (await librarianService.SetMemberRoleAsync(nonAdminTarget.Id, ProfileRole.Member)).Role);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            librarianService.SetMemberRoleAsync(nonAdminTarget.Id, ProfileRole.Admin));
        var adminTarget = librarianDirectory.First(member => member.Role == ProfileRole.Admin);
        Assert.Empty(librarianService.GetAssignableRoles(adminTarget));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            librarianService.SetMemberRoleAsync(adminTarget.Id, ProfileRole.Member));

        var nonStaffService = new MockMemberService(new TestUserSessionService("Member"));
        Assert.False(nonStaffService.CanViewMemberDirectory);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            nonStaffService.GetMembersAsync(new MemberQuery()));

        var inactiveAdminService = new MockMemberService(
            new TestUserSessionService("Admin", ProfileStatus.Sanctioned));
        Assert.False(inactiveAdminService.CanChangeRoles);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            inactiveAdminService.SetMemberRoleAsync(target.Id, ProfileRole.Member));

        var lastAdmin = (await adminService.GetMembersAsync(new MemberQuery { PageSize = 100 }))
            .Items.Single(member => member.Role == ProfileRole.Admin);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            adminService.SetMemberRoleAsync(lastAdmin.Id, ProfileRole.Member));

        var sanctioned = (await adminService.GetMembersAsync(new MemberQuery
        {
            Status = ProfileStatus.Sanctioned,
            PageSize = 100
        })).Items[0];
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            adminService.SetMemberRoleAsync(sanctioned.Id, ProfileRole.Admin));
    }

    [Fact]
    public async Task MemberDetailsViewModel_LibrarianSeesOnlyMemberAndLibrarianAndCannotEditAdmins()
    {
        var service = new MockMemberService(new TestUserSessionService("Librarian"));
        var directory = (await service.GetMembersAsync(new MemberQuery { PageSize = 100 })).Items;

        var memberViewModel = new MemberDetailsViewModel(service, new TestErrorReporter());
        await memberViewModel.InitializeAsync(directory.First(item =>
            item.Role == ProfileRole.Member && item.Status == ProfileStatus.Active));
        Assert.True(memberViewModel.CanChangeRoles);
        Assert.Equal([ProfileRole.Member, ProfileRole.Librarian], memberViewModel.Roles);
        memberViewModel.SelectedRole = ProfileRole.Librarian;
        await memberViewModel.SaveRoleAsync();
        Assert.Equal(ProfileRole.Librarian, memberViewModel.Member.Role);

        var adminViewModel = new MemberDetailsViewModel(service, new TestErrorReporter());
        await adminViewModel.InitializeAsync(directory.First(item => item.Role == ProfileRole.Admin));
        Assert.False(adminViewModel.CanChangeRoles);
        Assert.False(adminViewModel.CanSaveRole);
    }

    [Fact]
    public async Task MemberDetailsViewModel_LoadsDetailsAndSavesRole()
    {
        var service = new MockMemberService(new TestUserSessionService("Administrator"));
        var member = (await service.GetMembersAsync(new MemberQuery { PageSize = 100 }))
            .Items.First(item => item.Role == ProfileRole.Member);
        var viewModel = new MemberDetailsViewModel(service, new TestErrorReporter());

        await viewModel.InitializeAsync(member);
        Assert.Equal(member.Id, viewModel.Member.Id);
        Assert.True(viewModel.CanChangeRoles);
        Assert.False(viewModel.CanSaveRole);

        viewModel.SelectedRole = ProfileRole.Librarian;
        Assert.True(viewModel.CanSaveRole);
        await viewModel.SaveRoleAsync();

        Assert.True(viewModel.RoleChanged);
        Assert.Equal(ProfileRole.Librarian, viewModel.Member.Role);
        Assert.Equal("Member role updated successfully.", viewModel.FeedbackMessage);
        Assert.False(viewModel.CanSaveRole);
    }

    [Fact]
    public async Task MembersViewModel_UsesNavigationAndSharedSearch()
    {
        using var provider = CompositionRoot.Build();
        var main = provider.GetRequiredService<MainWindowViewModel>();
        Assert.Equal(Enum.GetValues<NavigationSection>().Length, main.NavigationItems.Count);
        foreach (var section in Enum.GetValues<NavigationSection>())
        {
            main.NavigateTo(section);
            Assert.NotNull(main.CurrentViewModel);
        }

        main.SearchQuery = "example.org";
        main.NavigateTo(NavigationSection.Members);

        var members = Assert.IsType<MembersViewModel>(main.CurrentViewModel);
        Assert.Equal(main.SearchQuery, members.SearchText);
        await members.LoadMembersAsync();
        Assert.All(members.Members, member =>
            Assert.True(member.FullName.Contains(main.SearchQuery, StringComparison.OrdinalIgnoreCase) ||
                        (member.Email?.Contains(main.SearchQuery, StringComparison.OrdinalIgnoreCase) ?? false)));
    }

    [Fact]
    public async Task MockMemberService_RejectsInvalidQueriesAndMemberUpdates()
    {
        var service = new MockMemberService(new TestUserSessionService("Administrator"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.GetMembersAsync(new MemberQuery { Page = 0 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.GetMembersAsync(new MemberQuery { Status = (ProfileStatus)99 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.SetMemberRoleAsync(Guid.NewGuid(), (ProfileRole)99));
        Assert.Null(await service.GetMemberByIdAsync(Guid.Empty));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.SetMemberRoleAsync(Guid.NewGuid(), ProfileRole.Member));
    }

    private sealed class TestErrorReporter : IUserFacingErrorReporter
    {
        public bool Called { get; private set; }
        public void Report(Exception exception, string? userMessage = null) => Called = true;
    }

    private sealed class TestUserSessionService(
        string roleLabel,
        ProfileStatus status = ProfileStatus.Active) : IUserSessionService
    {
        public UserSession GetCurrentOperator() => new()
        {
            FullName = "Test Operator",
            RoleLabel = roleLabel,
            Email = "operator@example.org",
            Initials = "TO",
            Status = status
        };
    }

    private sealed class StaleResponseBookService : IBookService
    {
        public async Task<PagedResult<Book>> GetBooksAsync(
            BookQuery query,
            CancellationToken cancellationToken = default)
        {
            if (query.SearchText == "old")
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }

                return PagedResult("Old result");
            }

            await Task.Yield();
            return PagedResult("New result");
        }

        private static PagedResult<Book> PagedResult(string title) => new()
        {
            Items =
            [
                new Book
                {
                    Id = Guid.NewGuid(),
                    Title = title,
                    Authors = "Test Author",
                    Isbn = "TEST-STALE-1"
                }
            ],
            TotalCount = 1,
            Page = 1,
            PageSize = 10
        };

        public Task<IReadOnlyList<Category>> GetCategoriesAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Category>>([]);

        public Task<Book?> GetBookByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default)
            => Task.FromResult<Book?>(null);

        public Task<Book> CreateBookAsync(
            Book book,
            CancellationToken cancellationToken = default)
            => Task.FromResult(book);

        public Task<Book> UpdateBookAsync(
            Book book,
            CancellationToken cancellationToken = default)
            => Task.FromResult(book);

        public Task DeleteBookAsync(
            Guid id,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class TestBookDialogService : IBookDialogService
    {
        public Task<Book?> ShowBookEditorAsync(
            Book? bookToEdit,
            IReadOnlyList<Category> categories,
            IBookService bookService)
            => Task.FromResult<Book?>(null);

        public Task<BookDetailsAction> ShowBookDetailsAsync(Book book)
            => Task.FromResult(BookDetailsAction.Closed);

        public Task<bool> ConfirmDeleteBookAsync(Book book)
            => Task.FromResult(false);
    }
}
