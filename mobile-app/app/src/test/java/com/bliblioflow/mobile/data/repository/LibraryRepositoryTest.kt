package com.biblioflow.mobile.data.repository

import com.biblioflow.mobile.domain.result.OperationResult
import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.LoanStatus
import com.biblioflow.mobile.domain.model.Reservation
import com.biblioflow.mobile.domain.model.ReservationStatus
import com.biblioflow.mobile.presentation.MainDispatcherRule
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.createSupabaseClient
import io.github.jan.supabase.postgrest.Postgrest
import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.MockEngineConfig
import io.ktor.client.engine.mock.MockRequestHandleScope
import io.ktor.client.engine.mock.respond
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpMethod
import io.ktor.http.HttpStatusCode
import io.ktor.http.headersOf
import io.ktor.http.content.TextContent
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.runCurrent
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class LibraryRepositoryTest {
    @get:Rule
    val mainDispatcherRule = MainDispatcherRule()

    private val repository by lazy {
        SupabaseLibraryRepository(
            client = createSupabaseClient(
                supabaseUrl = "https://unit-test.supabase.co",
                supabaseKey = "unit-test-publishable-key"
            ) {
                httpEngine = MockEngine { error("Unexpected HTTP request in this unit test.") }
                install(Postgrest)
            },
            isConfigured = { true },
            currentUserId = { null }
        )
    }

    @Test
    fun profileReadWithoutSessionReturnsExplicitAuthorizationFailure() = runTest {
        val result = repository.fetchProfile()

        assertTrue(result is OperationResult.Failure)
        assertEquals(
            "Load profile failed: Your session has expired. Sign in again to continue.",
            (result as OperationResult.Failure).message
        )
    }

    @Test
    fun cancellationDuringPendingHttpRequestIsPropagated() = runTest {
        val requestStarted = CompletableDeferred<Unit>()
        val config = MockEngineConfig().apply {
            dispatcher = mainDispatcherRule.dispatcher
            addHandler {
                requestStarted.complete(Unit)
                awaitCancellation()
            }
        }
        val engine = MockEngine(config)
        val repository = createRepository(engine, currentUserId = { "member-1" })
        val request = launch { repository.fetchProfile() }

        runCurrent()
        assertTrue(requestStarted.isCompleted)
        request.cancelAndJoin()

        assertTrue(request.isCancelled)
    }

    @Test
    fun profileUpdateChangesOnlyTheCurrentUsersFullName() = runTest {
        lateinit var request: io.ktor.client.request.HttpRequestData
        val engine = MockEngine { capturedRequest ->
            request = capturedRequest
            jsonResponse(
                """[{"id":"member-1","full_name":"Updated Reader","email":"reader@example.test","role":"member","status":"active"}]"""
            )
        }

        val result = createRepository(engine, currentUserId = { "member-1" })
            .updateProfileName(" Updated Reader ")

        assertTrue(result is OperationResult.Success)
        assertEquals(
            "Updated Reader",
            (result as OperationResult.Success).value.fullName
        )
        assertEquals(HttpMethod.Patch, request.method)
        assertEquals("eq.member-1", request.url.parameters["id"])
        val body = (request.body as TextContent).text
        assertTrue(body.contains("\"full_name\":\"Updated Reader\""))
        assertTrue(!body.contains("\"role\""))
        assertTrue(!body.contains("\"status\""))
    }

    @Test
    fun profileReadSurfacesAuthorizationErrorsAsFailures() = runTest {
        val engine = MockEngine {
            jsonResponse(
                """{"message":"JWT expired"}""",
                status = HttpStatusCode.Unauthorized
            )
        }

        val result = createRepository(engine, currentUserId = { "member-1" }).fetchProfile()

        assertTrue(result is OperationResult.Failure)
        assertTrue((result as OperationResult.Failure).message.contains("Load profile failed"))
    }

    @Test
    fun profileReadSurfacesNetworkErrorsAsFailures() = runTest {
        val engine = MockEngine { throw java.io.IOException("Network unavailable") }

        val result = createRepository(engine, currentUserId = { "member-1" }).fetchProfile()

        assertTrue(result is OperationResult.Failure)
        assertTrue((result as OperationResult.Failure).message.contains("Network unavailable"))
    }

    @Test
    fun invalidCatalogPageIsRejectedBeforeNetworkAccess() = runTest {
        val result = repository.fetchCatalogPage(
            search = "",
            categoryId = null,
            page = -1,
            pageSize = 30
        )

        assertTrue(result is OperationResult.Failure)
        assertEquals(
            "Load catalog failed: Page index cannot be negative.",
            (result as OperationResult.Failure).message
        )
    }

    @Test
    fun productionCatalogUsesTheExistingScalarAvailabilityRpc() = runTest {
        val requests = mutableListOf<io.ktor.client.request.HttpRequestData>()
        val engine = MockEngine { request ->
            requests += request
            when (request.url.encodedPath) {
                "/rest/v1/books" -> jsonResponse(
                    """[{"id":"book-1","title":"The Library","authors":"A. Writer","isbn":"9780000000001","language":"en","categories":{"id":"category-1","name":"Fiction"}}]"""
                )
                "/rest/v1/rpc/get_book_availability" -> jsonResponse("2")
                else -> error("Unexpected request path: ${request.url.encodedPath}")
            }
        }

        val result = createRepository(engine).fetchCatalogPage("", null, 0, 30)

        assertTrue(result is OperationResult.Success)
        val book = (result as OperationResult.Success).value.single()
        assertEquals(2L, book.availableCopies)
        assertEquals(null, book.coverImageUrl)
        val booksRequest = requests.first { it.url.encodedPath == "/rest/v1/books" }
        assertTrue(booksRequest.url.parameters["select"]?.contains("cover_image_url") == false)
        assertTrue(booksRequest.url.parameters["select"]?.contains("categories(id,name)") == true)
        assertTrue(requests.any { it.url.encodedPath == "/rest/v1/rpc/get_book_availability" })
        assertTrue(requests.none { it.url.encodedPath.contains("/copies") })
    }

    @Test
    fun fetchBookUsesItsIdentifierAndTheExistingAvailabilityRpc() = runTest {
        val requests = mutableListOf<io.ktor.client.request.HttpRequestData>()
        val engine = MockEngine { request ->
            requests += request
            when (request.url.encodedPath) {
                "/rest/v1/books" -> jsonResponse(
                    """[{"id":"book-1","title":"The Library","authors":"A. Writer","isbn":"9780000000001","language":"en","categories":{"id":"category-1","name":"Fiction"}}]"""
                )
                "/rest/v1/rpc/get_book_availability" -> jsonResponse("3")
                else -> error("Unexpected request path: ${request.url.encodedPath}")
            }
        }

        val result = createRepository(engine).fetchBook("book-1")

        assertTrue(result is OperationResult.Success)
        val book = (result as OperationResult.Success).value
        assertEquals("book-1", book?.id)
        assertEquals(3L, book?.availableCopies)
        val bookRequest = requests.first { it.url.encodedPath == "/rest/v1/books" }
        assertEquals("eq.book-1", bookRequest.url.parameters["id"])
        assertTrue(requests.any { it.url.encodedPath == "/rest/v1/rpc/get_book_availability" })
        assertTrue(requests.none { it.url.encodedPath.contains("/copies") })
    }

    @Test
    fun fetchBookReturnsEmptyWhenTheBookWasDeleted() = runTest {
        val requests = mutableListOf<io.ktor.client.request.HttpRequestData>()
        val engine = MockEngine { request ->
            requests += request
            jsonResponse("[]")
        }

        val result = createRepository(engine).fetchBook("deleted-book")

        assertEquals(OperationResult.Success(null), result)
        assertEquals(1, requests.size)
        assertEquals("/rest/v1/books", requests.single().url.encodedPath)
    }

    @Test
    fun pendingSchemaCatalogUsesPaginatedAggregateRpcAndMapsCoverImage() = runTest {
        val requests = mutableListOf<io.ktor.client.request.HttpRequestData>()
        val engine = MockEngine { request ->
            requests += request
            when (request.url.encodedPath) {
                "/rest/v1/rpc/get_member_catalog_page" -> jsonResponse(
                    """[{"id":"book-1","title":"The Library","authors":"A. Writer","isbn":"9780000000001","language":"en","cover_image_url":"https://images.example.test/book-1.jpg","available_copies":4}]"""
                )
                else -> error("Unexpected request path: ${request.url.encodedPath}")
            }
        }

        val result = createRepository(engine, usePendingMemberReadRpcs = true)
            .fetchCatalogPage("", null, 0, 30)

        assertTrue(result is OperationResult.Success)
        val book = (result as OperationResult.Success).value.single()
        assertEquals(4L, book.availableCopies)
        assertEquals("https://images.example.test/book-1.jpg", book.coverImageUrl)
        val catalogRequest = requests.single()
        assertEquals("/rest/v1/rpc/get_member_catalog_page", catalogRequest.url.encodedPath)
        assertEquals(HttpMethod.Post, catalogRequest.method)
        val parameters = (catalogRequest.body as TextContent).text
        assertTrue(parameters.contains("\"p_search\":null"))
        assertTrue(parameters.contains("\"p_limit\":30"))
        assertTrue(parameters.contains("\"p_offset\":0"))
        assertTrue(requests.none { it.url.encodedPath == "/rest/v1/rpc/get_books_availability" })
    }

    @Test
    fun pendingSchemaCategoryFilterUsesPublicBooksAndBatchedAvailability() = runTest {
        val requests = mutableListOf<io.ktor.client.request.HttpRequestData>()
        val engine = MockEngine { request ->
            requests += request
            when (request.url.encodedPath) {
                "/rest/v1/books" -> jsonResponse(
                    """[{"id":"book-1","title":"The Library","authors":"A. Writer","isbn":"9780000000001","language":"en","cover_image_url":"https://images.example.test/book-1.jpg","categories":{"id":"category-1","name":"Fiction"}}]"""
                )
                "/rest/v1/rpc/get_books_availability" -> jsonResponse(
                    """[{"book_id":"book-1","available_copies":4}]"""
                )
                else -> error("Unexpected request path: ${request.url.encodedPath}")
            }
        }

        val result = createRepository(engine, usePendingMemberReadRpcs = true)
            .fetchCatalogPage("", "category-1", 0, 30)

        assertTrue(result is OperationResult.Success)
        val book = (result as OperationResult.Success).value.single()
        assertEquals(4L, book.availableCopies)
        assertEquals("Fiction", book.category)
        val booksRequest = requests.first { it.url.encodedPath == "/rest/v1/books" }
        assertEquals("eq.category-1", booksRequest.url.parameters["category_id"])
        assertTrue(booksRequest.url.parameters["select"]?.contains("cover_image_url") == true)
        assertTrue(requests.any { it.url.encodedPath == "/rest/v1/rpc/get_books_availability" })
        assertTrue(requests.none { it.url.encodedPath == "/rest/v1/rpc/get_member_catalog_page" })
    }

    @Test
    fun pendingLoanReadMapsOnlyTheMemberLoanProjection() = runTest {
        val requests = mutableListOf<io.ktor.client.request.HttpRequestData>()
        val engine = MockEngine { request ->
            requests += request
            when (request.url.encodedPath) {
                "/rest/v1/rpc/get_member_loans" -> jsonResponse(
                    """[{"id":"loan-1","loan_date":"2026-11-01T10:00:00Z","due_date":"2026-11-15T10:00:00Z","return_date":null,"renewals_count":0,"status":"active","book_title":"The Library","book_authors":"A. Writer"}]"""
                )
                else -> error("Unexpected request path: ${request.url.encodedPath}")
            }
        }

        val result = createRepository(
            engine,
            usePendingMemberReadRpcs = true,
            currentUserId = { "member-1" }
        ).fetchLoans()

        assertTrue(result is OperationResult.Success)
        val loan = (result as OperationResult.Success).value.single()
        assertEquals("The Library", loan.bookTitle)
        assertEquals("A. Writer", loan.bookAuthors)
        assertEquals("/rest/v1/rpc/get_member_loans", requests.single().url.encodedPath)
    }

    @Test
    fun reservationsReadThePhysicalDisplayColumnsUnderTheCurrentUserFilter() = runTest {
        lateinit var request: io.ktor.client.request.HttpRequestData
        val engine = MockEngine { capturedRequest ->
            request = capturedRequest
            jsonResponse(
                """[{"id":"reservation-1","book_id":"book-1","requested_at":"2026-11-01T10:00:00Z","pickup_deadline":null,"status":"pending","borrower_name":"A. Reader","book_title":"The Library"}]"""
            )
        }

        val result = createRepository(engine, currentUserId = { "member-1" }).fetchReservations()

        assertTrue(result is OperationResult.Success)
        val reservation = (result as OperationResult.Success).value.single()
        assertEquals("A. Reader", reservation.borrowerName)
        assertEquals("The Library", reservation.bookTitle)
        assertEquals("eq.member-1", request.url.parameters["user_id"])
        assertEquals(
            "id,book_id,requested_at,pickup_deadline,status,borrower_name,book_title",
            request.url.parameters["select"]
        )
    }

    @Test
    fun sanctionsReadNullableBookTitleAndPhysicalBorrowerColumns() = runTest {
        lateinit var request: io.ktor.client.request.HttpRequestData
        val engine = MockEngine { capturedRequest ->
            request = capturedRequest
            jsonResponse(
                """[{"id":"sanction-1","loan_id":"loan-1","start_date":"2026-11-01T10:00:00Z","end_date":"2026-11-03T10:00:00Z","reason":"Late return","status":"active","borrower_name":"A. Reader","book_title":null}]"""
            )
        }

        val result = createRepository(engine, currentUserId = { "member-1" }).fetchActiveSanctions()

        assertTrue(result is OperationResult.Success)
        val sanction = (result as OperationResult.Success).value.single()
        assertEquals("A. Reader", sanction.borrowerName)
        assertEquals(null, sanction.bookTitle)
        assertEquals("eq.member-1", request.url.parameters["user_id"])
        assertEquals(
            "id,loan_id,start_date,end_date,reason,status,borrower_name,book_title",
            request.url.parameters["select"]
        )
    }

    @Test
    fun productionReservationUsesTheDeployedRpcParameterAndServerResponse() = runTest {
        lateinit var request: io.ktor.client.request.HttpRequestData
        val engine = MockEngine { capturedRequest ->
            request = capturedRequest
            jsonResponse(
                """[{"id":"reservation-1","book_id":"book-1","requested_at":"2026-11-30T10:00:00Z","pickup_deadline":null,"status":"pending","borrower_name":"A. Reader","book_title":"The Library"}]"""
            )
        }
        val book = Book(
            id = "book-1",
            title = "The Library",
            authors = "A. Writer",
            isbn = "9780000000001",
            language = "en",
            availableCopies = 0
        )

        val result = createRepository(engine, currentUserId = { "member-1" }).reserve(book)

        assertTrue(
            (result as? OperationResult.Failure)?.message ?: "Expected operation to succeed",
            result is OperationResult.Success
        )
        val reservation = (result as OperationResult.Success).value
        assertEquals("A. Reader", reservation.borrowerName)
        assertEquals("The Library", reservation.bookTitle)
        assertEquals("/rest/v1/rpc/create_reservation", request.url.encodedPath)
        assertEquals(HttpMethod.Post, request.method)
        assertTrue((request.body as TextContent).text.contains("\"p_book_id\":\"book-1\""))
    }

    @Test
    fun reservationDoesNotRejectAStaleAvailabilitySnapshotLocally() = runTest {
        lateinit var request: io.ktor.client.request.HttpRequestData
        val engine = MockEngine { capturedRequest ->
            request = capturedRequest
            jsonResponse(
                """[{"id":"reservation-1","book_id":"book-1","requested_at":"2026-11-30T10:00:00Z","pickup_deadline":"2026-12-03T10:00:00Z","status":"ready_for_pickup"}]"""
            )
        }
        val book = Book(
            id = "book-1",
            title = "The Library",
            authors = "A. Writer",
            isbn = "9780000000001",
            language = "en",
            availableCopies = 1
        )

        val result = createRepository(engine, currentUserId = { "member-1" }).reserve(book)

        assertTrue(result is OperationResult.Success)
        assertEquals("/rest/v1/rpc/create_reservation", request.url.encodedPath)
        assertEquals(
            ReservationStatus.READY_FOR_PICKUP,
            (result as OperationResult.Success).value.status
        )
    }

    @Test
    fun reservationRecoversConfirmedServerStateAfterTheResponseIsLost() = runTest {
        val requests = mutableListOf<io.ktor.client.request.HttpRequestData>()
        val engine = MockEngine { request ->
            requests += request
            when (request.url.encodedPath) {
                "/rest/v1/rpc/create_reservation" ->
                    throw java.io.IOException("Connection reset")
                "/rest/v1/reservations" -> jsonResponse(
                    """[{"id":"reservation-1","book_id":"book-1","requested_at":"2026-11-30T10:00:00Z","pickup_deadline":null,"status":"pending","books":{"title":"The Library"}}]"""
                )
                else -> error("Unexpected request path: ${request.url.encodedPath}")
            }
        }
        val book = Book(
            id = "book-1",
            title = "The Library",
            authors = "A. Writer",
            isbn = "9780000000001",
            language = "en"
        )

        val result = createRepository(engine, currentUserId = { "member-1" }).reserve(book)

        assertEquals(OperationResult.Success(
            Reservation(
                id = "reservation-1",
                bookId = "book-1",
                requestedAt = "2026-11-30T10:00:00Z",
                status = ReservationStatus.PENDING,
                bookTitle = "The Library"
            )
        ), result)
        assertEquals(
            listOf("/rest/v1/rpc/create_reservation", "/rest/v1/reservations"),
            requests.map { it.url.encodedPath }
        )
    }

    @Test
    fun reservationRemainsAFailureWhenTheServerConfirmsNoReservationExists() = runTest {
        val engine = MockEngine { request ->
            when (request.url.encodedPath) {
                "/rest/v1/rpc/create_reservation" ->
                    throw java.io.IOException("Connection reset")
                "/rest/v1/reservations" -> jsonResponse("[]")
                else -> error("Unexpected request path: ${request.url.encodedPath}")
            }
        }
        val book = Book(
            id = "book-1",
            title = "The Library",
            authors = "A. Writer",
            isbn = "9780000000001",
            language = "en"
        )

        val result = createRepository(engine, currentUserId = { "member-1" }).reserve(book)

        assertTrue(result is OperationResult.Failure)
        assertTrue(
            (result as OperationResult.Failure).message.contains("Connection reset")
        )
    }

    @Test
    fun duplicateReservationResponseRemainsABusinessFailure() = runTest {
        val engine = MockEngine {
            jsonResponse(
                """{"code":"P0001","message":"There is already an active reservation for this book"}""",
                status = HttpStatusCode.Conflict
            )
        }
        val book = Book(
            id = "book-1",
            title = "The Library",
            authors = "A. Writer",
            isbn = "9780000000001",
            language = "en"
        )

        val result = createRepository(engine, currentUserId = { "member-1" }).reserve(book)

        assertTrue(result is OperationResult.Failure)
        assertTrue(
            (result as OperationResult.Failure).message
                .contains("There is already an active reservation for this book")
        )
    }

    @Test
    fun productionReservationCancellationUsesTheDeployedRpcParameter() = runTest {
        lateinit var request: io.ktor.client.request.HttpRequestData
        val engine = MockEngine { capturedRequest ->
            request = capturedRequest
            jsonResponse(
                """[{"id":"reservation-1","book_id":"book-1","requested_at":"2026-11-30T10:00:00Z","pickup_deadline":null,"status":"cancelled"}]"""
            )
        }
        val reservation = Reservation(
            id = "reservation-1",
            bookId = "book-1",
            requestedAt = "2026-11-30T10:00:00Z",
            status = ReservationStatus.PENDING,
            bookTitle = "The Library"
        )

        val result = createRepository(engine, currentUserId = { "member-1" })
            .cancelReservation(reservation)

        assertTrue(
            (result as? OperationResult.Failure)?.message ?: "Expected operation to succeed",
            result is OperationResult.Success
        )
        assertEquals("/rest/v1/rpc/cancel_reservation", request.url.encodedPath)
        assertTrue(
            (request.body as TextContent).text
                .contains("\"p_reservation_id\":\"reservation-1\"")
        )
    }

    @Test
    fun cancellationRecoversConfirmedCancelledStateAfterTheResponseIsLost() = runTest {
        val requests = mutableListOf<io.ktor.client.request.HttpRequestData>()
        val engine = MockEngine { request ->
            requests += request
            when (request.url.encodedPath) {
                "/rest/v1/rpc/cancel_reservation" ->
                    throw java.io.IOException("Connection reset")
                "/rest/v1/reservations" -> jsonResponse(
                    """[{"id":"reservation-1","book_id":"book-1","requested_at":"2026-11-30T10:00:00Z","pickup_deadline":null,"status":"cancelled"}]"""
                )
                else -> error("Unexpected request path: ${request.url.encodedPath}")
            }
        }
        val reservation = Reservation(
            id = "reservation-1",
            bookId = "book-1",
            requestedAt = "2026-11-30T10:00:00Z",
            status = ReservationStatus.PENDING,
            bookTitle = "The Library"
        )

        val result = createRepository(engine, currentUserId = { "member-1" })
            .cancelReservation(reservation)

        assertEquals(OperationResult.Success(Unit), result)
        assertEquals(
            listOf("/rest/v1/rpc/cancel_reservation", "/rest/v1/reservations"),
            requests.map { it.url.encodedPath }
        )
    }

    @Test
    fun repeatedCancellationIsSuccessfulWhenTheServerConfirmsItIsAlreadyCancelled() = runTest {
        val requests = mutableListOf<io.ktor.client.request.HttpRequestData>()
        val engine = MockEngine { request ->
            requests += request
            when (request.url.encodedPath) {
                "/rest/v1/rpc/cancel_reservation" -> jsonResponse(
                    """{"code":"P0001","message":"Only pending or ready reservations can be cancelled"}""",
                    status = HttpStatusCode.BadRequest
                )
                "/rest/v1/reservations" -> jsonResponse(
                    """[{"id":"reservation-1","book_id":"book-1","requested_at":"2026-11-30T10:00:00Z","pickup_deadline":null,"status":"cancelled"}]"""
                )
                else -> error("Unexpected request path: ${request.url.encodedPath}")
            }
        }
        val reservation = Reservation(
            id = "reservation-1",
            bookId = "book-1",
            requestedAt = "2026-11-30T10:00:00Z",
            status = ReservationStatus.PENDING,
            bookTitle = "The Library"
        )

        val result = createRepository(engine, currentUserId = { "member-1" })
            .cancelReservation(reservation)

        assertEquals(OperationResult.Success(Unit), result)
        assertEquals(
            listOf("/rest/v1/rpc/cancel_reservation", "/rest/v1/reservations"),
            requests.map { it.url.encodedPath }
        )
    }

    @Test
    fun cancellationDoesNotTreatAnUnchangedReservationAsSuccess() = runTest {
        val engine = MockEngine { request ->
            when (request.url.encodedPath) {
                "/rest/v1/rpc/cancel_reservation" -> jsonResponse(
                    """{"code":"42501","message":"You cannot cancel this reservation"}""",
                    status = HttpStatusCode.Forbidden
                )
                else -> error("Unexpected request path: ${request.url.encodedPath}")
            }
        }
        val reservation = Reservation(
            id = "reservation-1",
            bookId = "book-1",
            requestedAt = "2026-11-30T10:00:00Z",
            status = ReservationStatus.PENDING,
            bookTitle = "The Library"
        )

        val result = createRepository(engine, currentUserId = { "member-1" })
            .cancelReservation(reservation)

        assertTrue(result is OperationResult.Failure)
        assertTrue(
            (result as OperationResult.Failure).message
                .contains("You cannot cancel this reservation")
        )
    }

    @Test
    fun productionLoanRenewalUsesTheDeployedRpcParameter() = runTest {
        lateinit var request: io.ktor.client.request.HttpRequestData
        val engine = MockEngine { capturedRequest ->
            request = capturedRequest
            jsonResponse(
                """[{"id":"loan-1","loan_date":"2026-11-20T10:00:00Z","due_date":"2026-12-18T10:00:00Z","return_date":null,"renewals_count":1,"status":"active"}]"""
            )
        }
        val loan = Loan(
            id = "loan-1",
            loanDate = "2026-11-20T10:00:00Z",
            dueDate = "2026-12-04T10:00:00Z",
            renewalsCount = 0,
            status = LoanStatus.ACTIVE
        )

        val result = createRepository(engine, currentUserId = { "member-1" }).renewLoan(loan)

        assertTrue(
            (result as? OperationResult.Failure)?.message ?: "Expected operation to succeed",
            result is OperationResult.Success
        )
        assertEquals("/rest/v1/rpc/renew_loan", request.url.encodedPath)
        assertTrue((request.body as TextContent).text.contains("\"p_loan_id\":\"loan-1\""))
    }

    @Test
    fun renewalIsNotSuccessfulUnlessTheServerReturnsAnUpdatedActiveLoan() = runTest {
        val engine = MockEngine { request ->
            assertEquals("/rest/v1/rpc/renew_loan", request.url.encodedPath)
            jsonResponse(
                """[{"id":"loan-1","loan_date":"2026-11-20T10:00:00Z","due_date":"2026-12-04T10:00:00Z","return_date":null,"renewals_count":0,"status":"active"}]"""
            )
        }
        val loan = Loan(
            id = "loan-1",
            loanDate = "2026-11-20T10:00:00Z",
            dueDate = "2026-12-04T10:00:00Z",
            renewalsCount = 0,
            status = LoanStatus.ACTIVE
        )

        val result = createRepository(engine, currentUserId = { "member-1" }).renewLoan(loan)

        assertTrue(result is OperationResult.Failure)
        assertTrue(
            (result as OperationResult.Failure).message
                .contains("The server did not confirm the loan renewal")
        )
    }

    @Test
    fun renewalRecoversConfirmedServerStateAfterTheResponseIsLost() = runTest {
        val requests = mutableListOf<io.ktor.client.request.HttpRequestData>()
        val engine = MockEngine { request ->
            requests += request
            when (request.url.encodedPath) {
                "/rest/v1/rpc/renew_loan" ->
                    throw java.io.IOException("Connection reset")
                "/rest/v1/loans" -> jsonResponse(
                    """[{"id":"loan-1","loan_date":"2026-11-20T10:00:00Z","due_date":"2026-12-18T10:00:00Z","return_date":null,"renewals_count":1,"status":"active"}]"""
                )
                else -> error("Unexpected request path: ${request.url.encodedPath}")
            }
        }
        val loan = Loan(
            id = "loan-1",
            loanDate = "2026-11-20T10:00:00Z",
            dueDate = "2026-12-04T10:00:00Z",
            renewalsCount = 0,
            status = LoanStatus.ACTIVE
        )

        val result = createRepository(engine, currentUserId = { "member-1" }).renewLoan(loan)

        assertEquals(OperationResult.Success(Unit), result)
        assertEquals(
            listOf("/rest/v1/rpc/renew_loan", "/rest/v1/loans"),
            requests.map { it.url.encodedPath }
        )
    }

    @Test
    fun reservationSanctionRpcErrorIsPreservedAsAFailure() = runTest {
        val engine = MockEngine { request ->
            assertEquals("/rest/v1/rpc/create_reservation", request.url.encodedPath)
            respond(
                content = """{"message":"Account has an active sanction and cannot create reservations"}""",
                status = HttpStatusCode.Forbidden,
                headers = headersOf(HttpHeaders.ContentType, "application/json")
            )
        }
        val book = Book(
            id = "book-1",
            title = "The Library",
            authors = "A. Writer",
            isbn = "9780000000001",
            language = "en",
            availableCopies = 0
        )

        val result = createRepository(
            engine,
            currentUserId = { "member-1" }
        ).reserve(book)

        assertTrue(result is OperationResult.Failure)
        assertTrue(
            (result as OperationResult.Failure).message.contains(
                "active sanction",
                ignoreCase = true
            )
        )
    }

    private fun createRepository(
        engine: MockEngine,
        usePendingMemberReadRpcs: Boolean = false,
        currentUserId: () -> String? = { null }
    ) = SupabaseLibraryRepository(
        client = createClient(engine),
        usePendingMemberReadRpcs = usePendingMemberReadRpcs,
        isConfigured = { true },
        currentUserId = currentUserId
    )

    private fun createClient(engine: MockEngine): SupabaseClient =
        createSupabaseClient(
            supabaseUrl = "https://unit-test.supabase.co",
            supabaseKey = "unit-test-publishable-key"
        ) {
            httpEngine = engine
            install(Postgrest)
        }

    private fun MockRequestHandleScope.jsonResponse(
        content: String,
        status: HttpStatusCode = HttpStatusCode.OK
    ) = respond(
        content = content,
        status = status,
        headers = headersOf(HttpHeaders.ContentType, "application/json")
    )
}
