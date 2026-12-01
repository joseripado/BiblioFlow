package com.biblioflow.mobile.presentation.member

import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.Category
import com.biblioflow.mobile.domain.model.Dashboard
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.Profile
import com.biblioflow.mobile.domain.model.Reservation
import com.biblioflow.mobile.domain.model.Sanction
import com.biblioflow.mobile.domain.repository.LibraryRepository
import com.biblioflow.mobile.domain.result.OperationResult
import com.biblioflow.mobile.domain.result.UiState
import com.biblioflow.mobile.presentation.MainDispatcherRule
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class MemberViewModelTest {
    @get:Rule
    val mainDispatcherRule = MainDispatcherRule()

    @Test
    fun catalogNetworkFailureProducesErrorState() = runTest(mainDispatcherRule.dispatcher) {
        val repository = FakeLibraryRepository().apply {
            catalogResult = OperationResult.Failure("Network unavailable")
        }
        val viewModel = MemberViewModel(repository)

        viewModel.start()
        advanceTimeBy(301)
        advanceUntilIdle()

        assertEquals(UiState.Error("Network unavailable"), viewModel.catalogState.value)
    }

    @Test
    fun missingBookDetailsProducesEmptyState() = runTest(mainDispatcherRule.dispatcher) {
        val repository = FakeLibraryRepository().apply {
            bookResult = OperationResult.Success(null)
        }
        val viewModel = MemberViewModel(repository)

        viewModel.loadBookDetails("deleted-book")
        advanceUntilIdle()

        assertEquals("deleted-book", repository.requestedBookId)
        assertEquals(UiState.Empty, viewModel.bookDetailsState.value)
    }

    @Test
    fun bookDetailsLoadsUsingTheRequestedIdentifier() = runTest(mainDispatcherRule.dispatcher) {
        val book = Book(
            id = "book-1",
            title = "The Library",
            authors = "A. Writer",
            isbn = "9780000000001",
            language = "en"
        )
        val repository = FakeLibraryRepository().apply {
            bookResult = OperationResult.Success(book)
        }
        val viewModel = MemberViewModel(repository)

        viewModel.loadBookDetails("book-1")
        advanceUntilIdle()

        assertEquals("book-1", repository.requestedBookId)
        assertEquals(UiState.Success(book), viewModel.bookDetailsState.value)
    }

    @Test
    fun catalogRefreshKeepsTheVisibleBooksUntilTheRequestCompletes() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository()
            val visibleBook = Book(
                id = "book-visible",
                title = "A Familiar Book",
                authors = "A. Writer",
                isbn = "9780000000001",
                language = "en"
            )
            repository.catalogResult = OperationResult.Success(listOf(visibleBook))
            val viewModel = MemberViewModel(repository)

            viewModel.start()
            advanceTimeBy(301)
            advanceUntilIdle()

            val refreshGate = CompletableDeferred<Unit>()
            repository.catalogRequest = { _, _ ->
                refreshGate.await()
                OperationResult.Success(listOf(visibleBook))
            }
            viewModel.refresh()
            runCurrent()

            assertEquals(UiState.Success(listOf(visibleBook)), viewModel.catalogState.value)
            assertTrue(viewModel.isCatalogPageLoading.value)

            refreshGate.complete(Unit)
            advanceUntilIdle()
            assertEquals(UiState.Success(listOf(visibleBook)), viewModel.catalogState.value)
            assertEquals(false, viewModel.isCatalogPageLoading.value)
        }

    @Test
    fun newSearchCancelsAnInFlightCatalogRequestAndShowsOnlyMatchingResults() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository()
            val oldSearchGate = CompletableDeferred<Unit>()
            val matchingBook = Book(
                id = "book-new",
                title = "New Search Result",
                authors = "A. Writer",
                isbn = "9780000000002",
                language = "en"
            )
            repository.catalogRequest = { query, _ ->
                if (query.isEmpty()) {
                    oldSearchGate.await()
                    OperationResult.Failure("Obsolete request")
                } else {
                    OperationResult.Success(listOf(matchingBook))
                }
            }
            val viewModel = MemberViewModel(repository)

            viewModel.start()
            advanceTimeBy(301)
            runCurrent()
            viewModel.updateSearchQuery("new")
            advanceTimeBy(301)
            advanceUntilIdle()

            assertEquals(UiState.Success(listOf(matchingBook)), viewModel.catalogState.value)
            assertEquals(false, viewModel.isCatalogPageLoading.value)
        }

    @Test
    fun memberRefreshExposesLoadingUntilProfileAndDashboardFinish() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository()
            val profileGate = CompletableDeferred<Unit>()
            repository.profileGate = profileGate
            val viewModel = MemberViewModel(repository)

            viewModel.loadMemberData()
            runCurrent()
            assertEquals(UiState.Loading, viewModel.loansState.value)

            profileGate.complete(Unit)
            advanceUntilIdle()
            assertTrue(viewModel.loansState.value is UiState.Success)
        }

    @Test
    fun memberRefreshKeepsThePreviousAccountSummaryVisible() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository()
            val viewModel = MemberViewModel(repository)

            viewModel.loadMemberData()
            advanceUntilIdle()
            val previousData = (viewModel.loansState.value as UiState.Success).value

            val refreshGate = CompletableDeferred<Unit>()
            repository.profileGate = refreshGate
            viewModel.loadMemberData()
            runCurrent()

            assertEquals(UiState.Success(previousData), viewModel.loansState.value)
            assertTrue(viewModel.isMemberDataRefreshing.value)

            refreshGate.complete(Unit)
            advanceUntilIdle()
            assertEquals(false, viewModel.isMemberDataRefreshing.value)
        }

    @Test
    fun profileNameUpdateRefreshesTheConfirmedProfile() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository().apply {
                profileUpdateResult = OperationResult.Success(
                    Profile("member-1", "Updated Reader", "reader@example.test", "member", "active")
                )
            }
            val viewModel = MemberViewModel(repository)

            viewModel.loadMemberData()
            advanceUntilIdle()
            viewModel.updateProfileName("Updated Reader")
            advanceUntilIdle()

            val state = viewModel.loansState.value as UiState.Success
            assertEquals("Updated Reader", state.value.profile.fullName)
            assertEquals(
                "Updated Reader",
                (viewModel.profileUpdateState.value as UiState.Success).value.fullName
            )
        }

    @Test
    fun reservationAuthorizationFailureIsReportedWithoutOptimisticSuccess() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository().apply {
                reserveResult = OperationResult.Failure("Reservation not permitted")
            }
            val viewModel = MemberViewModel(repository)
            val event = async { viewModel.events.first() }

            viewModel.reserve(
                Book(
                    id = "book-1",
                    title = "The Library",
                    authors = "A. Writer",
                    isbn = "9780000000001",
                    language = "en",
                    availableCopies = 0
                )
            )
            advanceUntilIdle()

            assertEquals("Reservation not permitted", event.await())
            assertTrue(viewModel.reservedBookIds.value.isEmpty())
        }

    @Test
    fun duplicateReservationTapsStartOnlyOneRepositoryRequest() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository()
            val reserveGate = CompletableDeferred<Unit>()
            repository.reserveGate = reserveGate
            val viewModel = MemberViewModel(repository)
            val book = Book(
                id = "book-1",
                title = "The Library",
                authors = "A. Writer",
                isbn = "9780000000001",
                language = "en",
                availableCopies = 0
            )

            viewModel.reserve(book)
            viewModel.reserve(book)
            runCurrent()

            assertEquals(1, repository.reserveCalls)
            reserveGate.complete(Unit)
            advanceUntilIdle()
        }
}

private class FakeLibraryRepository : LibraryRepository {
    var profileGate: CompletableDeferred<Unit>? = null
    var profileValue = Profile("member-1", "Reader", "reader@example.test", "member", "active")
    var requestedBookId: String? = null
    var bookResult: OperationResult<Book?> = OperationResult.Success(null)
    var catalogResult: OperationResult<List<Book>> = OperationResult.Success(emptyList())
    var catalogRequest: suspend (String, Int) -> OperationResult<List<Book>> =
        { _, _ -> catalogResult }
    var reserveResult: OperationResult<Reservation> =
        OperationResult.Failure("not configured")
    var profileUpdateResult: OperationResult<Profile> =
        OperationResult.Failure("not configured")
    var reserveGate: CompletableDeferred<Unit>? = null
    var reserveCalls = 0

    override suspend fun fetchProfile(): OperationResult<Profile> {
        profileGate?.await()
        return OperationResult.Success(profileValue)
    }

    override suspend fun updateProfileName(fullName: String): OperationResult<Profile> =
        profileUpdateResult.also { result ->
            if (result is OperationResult.Success) profileValue = result.value
        }

    override suspend fun fetchCategories(): OperationResult<List<Category>> =
        OperationResult.Success(emptyList())

    override suspend fun fetchCatalogPage(
        search: String,
        categoryId: String?,
        page: Int,
        pageSize: Int
    ): OperationResult<List<Book>> = catalogRequest(search, page)

    override suspend fun fetchBook(bookId: String): OperationResult<Book?> {
        requestedBookId = bookId
        return bookResult
    }

    override suspend fun fetchDashboard(): OperationResult<Dashboard> =
        OperationResult.Success(Dashboard(0, 0, 0, 0, 0))

    override suspend fun fetchLoans(): OperationResult<List<Loan>> =
        OperationResult.Success(emptyList())

    override suspend fun fetchReservations(): OperationResult<List<Reservation>> =
        OperationResult.Success(emptyList())

    override suspend fun fetchActiveSanctions(): OperationResult<List<Sanction>> =
        OperationResult.Success(emptyList())

    override suspend fun reserve(book: Book): OperationResult<Reservation> {
        reserveCalls++
        reserveGate?.await()
        return reserveResult
    }

    override suspend fun cancelReservation(reservation: Reservation): OperationResult<Unit> =
        OperationResult.Success(Unit)

    override suspend fun renewLoan(loan: Loan): OperationResult<Unit> =
        OperationResult.Success(Unit)
}
