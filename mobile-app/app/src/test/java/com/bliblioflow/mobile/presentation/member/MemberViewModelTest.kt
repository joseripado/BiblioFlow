package com.biblioflow.mobile.presentation.member

import androidx.lifecycle.ViewModelStore
import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.Category
import com.biblioflow.mobile.domain.model.Dashboard
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.Profile
import com.biblioflow.mobile.domain.model.Reservation
import com.biblioflow.mobile.domain.model.ReservationStatus
import com.biblioflow.mobile.domain.model.Sanction
import com.biblioflow.mobile.domain.repository.LibraryRepository
import com.biblioflow.mobile.domain.result.OperationResult
import com.biblioflow.mobile.domain.result.UiState
import com.biblioflow.mobile.presentation.MainDispatcherRule
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withContext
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
    fun refreshLoadsCatalogCategoriesAndMemberData() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository()
            val viewModel = MemberViewModel(repository)

            viewModel.refresh()
            advanceUntilIdle()

            assertEquals(1, repository.catalogFetchCalls)
            assertEquals(1, repository.categoryFetchCalls)
            assertEquals(1, repository.profileFetchCalls)
            assertTrue(viewModel.loansState.value is UiState.Success)
            assertTrue(viewModel.catalogState.value is UiState.Empty)
            assertTrue(viewModel.categoriesState.value is UiState.Empty)
        }

    @Test
    fun twoMemberRefreshRequestsRunOneAfterTheOther() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository()
            val firstRequestGate = CompletableDeferred<Unit>()
            repository.profileGate = firstRequestGate
            val viewModel = MemberViewModel(repository)

            viewModel.refresh()
            runCurrent()
            viewModel.refresh()
            assertEquals(1, repository.profileFetchCalls)

            firstRequestGate.complete(Unit)
            advanceUntilIdle()

            assertEquals(2, repository.profileFetchCalls)
            assertTrue(viewModel.loansState.value is UiState.Success)
            assertEquals(false, viewModel.isMemberDataRefreshing.value)
        }

    @Test
    fun manyRapidMemberRefreshesCoalesceIntoOneFollowUpLoad() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository()
            val firstRequestGate = CompletableDeferred<Unit>()
            repository.profileGate = firstRequestGate
            val viewModel = MemberViewModel(repository)

            viewModel.refresh()
            runCurrent()
            repeat(25) { viewModel.refresh() }
            assertEquals(1, repository.profileFetchCalls)

            firstRequestGate.complete(Unit)
            advanceUntilIdle()

            assertEquals(2, repository.profileFetchCalls)
            assertTrue(viewModel.loansState.value is UiState.Success)
        }

    @Test
    fun networkFailureIsShownAsAnErrorState() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository().apply {
                profileRequest = {
                    OperationResult.Failure("Load profile failed: Network unavailable")
                }
            }
            val viewModel = MemberViewModel(repository)

            viewModel.loadMemberData()
            advanceUntilIdle()

            assertEquals(
                UiState.Error("Load profile failed: Network unavailable"),
                viewModel.loansState.value
            )
            assertEquals(false, viewModel.isMemberDataRefreshing.value)
        }

    @Test
    fun cancellingPendingMemberLoadDoesNotShowAnError() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository().apply {
                profileRequest = { kotlinx.coroutines.awaitCancellation() }
            }
            val viewModel = MemberViewModel(repository)

            viewModel.loadMemberData()
            runCurrent()
            viewModel.clearMemberData()
            advanceUntilIdle()

            assertEquals(UiState.Empty, viewModel.loansState.value)
            assertEquals(false, viewModel.isMemberDataRefreshing.value)
            assertEquals(1, repository.cancelledProfileFetches)
        }

    @Test
    fun responseFromClearedRequestCannotReplaceNewerAccountData() =
        runTest(mainDispatcherRule.dispatcher) {
            val oldRequestStarted = CompletableDeferred<Unit>()
            val oldRequestGate = CompletableDeferred<Unit>()
            val oldProfile =
                Profile("member-old", "Old Reader", "old@example.test", "member", "active")
            val newProfile =
                Profile("member-new", "New Reader", "new@example.test", "member", "active")
            val repository = FakeLibraryRepository().apply {
                profileRequest = { requestNumber ->
                    if (requestNumber == 1) {
                        withContext(NonCancellable) {
                            oldRequestStarted.complete(Unit)
                            oldRequestGate.await()
                            OperationResult.Success(oldProfile)
                        }
                    } else {
                        OperationResult.Success(newProfile)
                    }
                }
            }
            val viewModel = MemberViewModel(repository)

            viewModel.loadMemberData()
            runCurrent()
            assertTrue(oldRequestStarted.isCompleted)

            viewModel.clearMemberData()
            viewModel.loadMemberData()
            advanceUntilIdle()
            assertEquals(
                newProfile,
                (viewModel.loansState.value as UiState.Success).value.profile
            )

            oldRequestGate.complete(Unit)
            advanceUntilIdle()
            assertEquals(
                newProfile,
                (viewModel.loansState.value as UiState.Success).value.profile
            )
        }

    @Test
    fun viewModelStoreDestructionCancelsPendingMemberRequest() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeLibraryRepository().apply {
                profileRequest = { kotlinx.coroutines.awaitCancellation() }
            }
            val viewModel = MemberViewModel(repository)
            val store = ViewModelStore().apply { put("member", viewModel) }

            viewModel.loadMemberData()
            runCurrent()
            viewModel.loadMemberData()
            runCurrent()
            store.clear()
            advanceUntilIdle()

            assertEquals(1, repository.profileFetchCalls)
            assertEquals(1, repository.cancelledProfileFetches)
            assertTrue(viewModel.loansState.value !is UiState.Error)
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
    fun cancellingReadyReservationRefreshesMemberDataAndCatalogue() =
        runTest(mainDispatcherRule.dispatcher) {
            val reservation = Reservation(
                id = "reservation-ready",
                bookId = "book-1",
                requestedAt = "2026-12-01T10:00:00Z",
                pickupDeadline = "2026-12-04T10:00:00Z",
                status = ReservationStatus.READY_FOR_PICKUP,
                bookTitle = "The Library"
            )
            val updatedBook = Book(
                id = "book-1",
                title = "The Library",
                authors = "A. Writer",
                isbn = "9780000000001",
                language = "en",
                availableCopies = 1
            )
            val repository = FakeLibraryRepository().apply {
                reservations += reservation
                catalogResult = OperationResult.Success(listOf(updatedBook))
            }
            val viewModel = MemberViewModel(repository)
            val event = async { viewModel.events.first() }

            viewModel.cancelReservation(reservation)
            advanceUntilIdle()

            assertEquals(
                "Reservation cancelled successfully.",
                event.await()
            )
            assertEquals(1, repository.cancelReservationCalls)
            assertEquals(1, repository.catalogFetchCalls)
            assertEquals(1, repository.dashboardFetchCalls)
            assertEquals(1, repository.reservationsFetchCalls)
            assertEquals(UiState.Success(listOf(updatedBook)), viewModel.catalogState.value)
            val memberData = (viewModel.loansState.value as UiState.Success).value
            assertTrue(memberData.reservations.isEmpty())
        }

    @Test
    fun confirmedCancellationUpdatesVisibleReservationBeforeRefreshFinishes() =
        runTest(mainDispatcherRule.dispatcher) {
            val reservation = Reservation(
                id = "reservation-ready",
                bookId = "book-1",
                requestedAt = "2026-12-01T10:00:00Z",
                status = ReservationStatus.READY_FOR_PICKUP,
                bookTitle = "The Library"
            )
            val repository = FakeLibraryRepository().apply {
                reservations += reservation
            }
            val viewModel = MemberViewModel(repository)

            viewModel.loadMemberData()
            advanceUntilIdle()
            repository.profileGate = CompletableDeferred()

            viewModel.cancelReservation(reservation)
            runCurrent()

            val current = (viewModel.loansState.value as UiState.Success).value
            assertEquals(1, current.reservations.size)
            assertEquals(
                ReservationStatus.CANCELLED,
                current.reservations.single().status
            )
            assertTrue(viewModel.reservationStatuses.value.isEmpty())
            assertTrue(viewModel.isMemberDataRefreshing.value)

            repository.profileGate?.complete(Unit)
            advanceUntilIdle()
            assertTrue(
                (viewModel.loansState.value as UiState.Success).value.reservations.isEmpty()
            )
        }

    @Test
    fun successfulReservationRefreshesCatalogAndMemberData() =
        runTest(mainDispatcherRule.dispatcher) {
            val book = Book(
                id = "book-1",
                title = "The Library",
                authors = "A. Writer",
                isbn = "9780000000001",
                language = "en",
                availableCopies = 0
            )
            val reservation = Reservation(
                id = "reservation-1",
                bookId = book.id,
                requestedAt = "2026-12-01T10:00:00Z",
                status = ReservationStatus.READY_FOR_PICKUP,
                bookTitle = book.title
            )
            val repository = FakeLibraryRepository().apply {
                reserveResult = OperationResult.Success(reservation)
                catalogResult = OperationResult.Success(listOf(book))
            }
            val viewModel = MemberViewModel(repository)
            val event = async { viewModel.events.first() }

            viewModel.reserve(book)
            advanceUntilIdle()

            assertEquals("Your reservation is active.", event.await())
            assertEquals(
                mapOf(book.id to ReservationStatus.READY_FOR_PICKUP),
                viewModel.reservationStatuses.value
            )
            assertEquals(1, repository.catalogFetchCalls)
            assertEquals(1, repository.dashboardFetchCalls)
            assertEquals(1, repository.reservationsFetchCalls)
            assertEquals(UiState.Success(listOf(book)), viewModel.catalogState.value)
            assertEquals(
                listOf(reservation),
                (viewModel.loansState.value as UiState.Success).value.reservations
            )
            assertTrue(viewModel.reservationInProgress.value.isEmpty())
        }

    @Test
    fun failedReservationReportsFailureAndRefreshesAuthoritativeState() =
        runTest(mainDispatcherRule.dispatcher) {
            val book = Book(
                id = "book-1",
                title = "The Library",
                authors = "A. Writer",
                isbn = "9780000000001",
                language = "en"
            )
            val repository = FakeLibraryRepository().apply {
                reserveResult = OperationResult.Failure(
                    "Reserve book failed: There is already an active reservation for this book"
                )
                reservations += Reservation(
                    id = "reservation-existing",
                    bookId = book.id,
                    requestedAt = "2026-12-01T10:00:00Z",
                    status = ReservationStatus.PENDING,
                    bookTitle = book.title
                )
            }
            val viewModel = MemberViewModel(repository)
            val event = async { viewModel.events.first() }

            viewModel.reserve(book)
            advanceUntilIdle()

            assertEquals(
                "Reserve book failed: There is already an active reservation for this book",
                event.await()
            )
            assertEquals(
                mapOf(book.id to ReservationStatus.PENDING),
                viewModel.reservationStatuses.value
            )
            assertEquals(1, repository.catalogFetchCalls)
            assertEquals(1, repository.dashboardFetchCalls)
            assertEquals(1, repository.reservationsFetchCalls)
            assertTrue(viewModel.reservationInProgress.value.isEmpty())
        }

    @Test
    fun duplicateCancellationTapsStartOnlyOneRepositoryRequest() =
        runTest(mainDispatcherRule.dispatcher) {
            val reservation = Reservation(
                id = "reservation-1",
                bookId = "book-1",
                requestedAt = "2026-12-01T10:00:00Z",
                status = ReservationStatus.PENDING,
                bookTitle = "The Library"
            )
            val repository = FakeLibraryRepository().apply {
                reservations += reservation
                cancelGate = CompletableDeferred()
            }
            val viewModel = MemberViewModel(repository)

            viewModel.cancelReservation(reservation)
            viewModel.cancelReservation(reservation)
            runCurrent()

            assertEquals(1, repository.cancelReservationCalls)
            repository.cancelGate?.complete(Unit)
            advanceUntilIdle()
        }

    @Test
    fun failedCancellationDoesNotShowSuccessOrRefreshMemberData() =
        runTest(mainDispatcherRule.dispatcher) {
            val reservation = Reservation(
                id = "reservation-1",
                bookId = "book-1",
                requestedAt = "2026-12-01T10:00:00Z",
                status = ReservationStatus.PENDING,
                bookTitle = "The Library"
            )
            val repository = FakeLibraryRepository().apply {
                cancelReservationResult =
                    OperationResult.Failure("Cancel reservation failed: Reservation not found")
            }
            val viewModel = MemberViewModel(repository)
            val event = async { viewModel.events.first() }

            viewModel.cancelReservation(reservation)
            advanceUntilIdle()

            assertEquals(
                "Cancel reservation failed: Reservation not found",
                event.await()
            )
            assertEquals(1, repository.catalogFetchCalls)
            assertEquals(1, repository.dashboardFetchCalls)
            assertEquals(1, repository.reservationsFetchCalls)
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
            assertTrue(viewModel.reservationStatuses.value.isEmpty())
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
    var profileFetchCalls = 0
    var cancelledProfileFetches = 0
    var profileRequest: suspend (Int) -> OperationResult<Profile> = {
        profileGate?.await()
        OperationResult.Success(profileValue)
    }
    val reservations = mutableListOf<Reservation>()
    var requestedBookId: String? = null
    var bookResult: OperationResult<Book?> = OperationResult.Success(null)
    var catalogResult: OperationResult<List<Book>> = OperationResult.Success(emptyList())
    var catalogRequest: suspend (String, Int) -> OperationResult<List<Book>> =
        { _, _ -> catalogResult }
    var reserveResult: OperationResult<Reservation> =
        OperationResult.Failure("not configured")
    var profileUpdateResult: OperationResult<Profile> =
        OperationResult.Failure("not configured")
    var cancelReservationResult: OperationResult<Unit> = OperationResult.Success(Unit)
    var catalogFetchCalls = 0
    var categoryFetchCalls = 0
    var dashboardFetchCalls = 0
    var reservationsFetchCalls = 0
    var cancelReservationCalls = 0
    var cancelGate: CompletableDeferred<Unit>? = null
    var reserveGate: CompletableDeferred<Unit>? = null
    var reserveCalls = 0

    override suspend fun fetchProfile(): OperationResult<Profile> {
        profileFetchCalls += 1
        return try {
            profileRequest(profileFetchCalls)
        } catch (cancelled: kotlinx.coroutines.CancellationException) {
            cancelledProfileFetches += 1
            throw cancelled
        }
    }

    override suspend fun updateProfileName(fullName: String): OperationResult<Profile> =
        profileUpdateResult.also { result ->
            if (result is OperationResult.Success) profileValue = result.value
        }

    override suspend fun fetchCategories(): OperationResult<List<Category>> {
        categoryFetchCalls++
        return OperationResult.Success(emptyList())
    }

    override suspend fun fetchCatalogPage(
        search: String,
        categoryId: String?,
        page: Int,
        pageSize: Int
    ): OperationResult<List<Book>> {
        catalogFetchCalls++
        return catalogRequest(search, page)
    }

    override suspend fun fetchBook(bookId: String): OperationResult<Book?> {
        requestedBookId = bookId
        return bookResult
    }

    override suspend fun fetchDashboard(): OperationResult<Dashboard> {
        dashboardFetchCalls++
        return OperationResult.Success(Dashboard(0, 0, 0, 0, 0))
    }

    override suspend fun fetchLoans(): OperationResult<List<Loan>> =
        OperationResult.Success(emptyList())

    override suspend fun fetchReservations(): OperationResult<List<Reservation>> {
        reservationsFetchCalls++
        return OperationResult.Success(reservations.toList())
    }

    override suspend fun fetchActiveSanctions(): OperationResult<List<Sanction>> =
        OperationResult.Success(emptyList())

    override suspend fun reserve(book: Book): OperationResult<Reservation> {
        reserveCalls++
        reserveGate?.await()
        return reserveResult.also { result ->
            if (result is OperationResult.Success) {
                reservations.removeAll { it.id == result.value.id }
                reservations += result.value
            }
        }
    }

    override suspend fun cancelReservation(reservation: Reservation): OperationResult<Unit> {
        cancelReservationCalls++
        cancelGate?.await()
        if (cancelReservationResult is OperationResult.Success) {
            reservations.removeAll { it.id == reservation.id }
        }
        return cancelReservationResult
    }

    override suspend fun renewLoan(loan: Loan): OperationResult<Unit> =
        OperationResult.Success(Unit)
}
