package com.biblioflow.mobile.data.repository

import com.biblioflow.mobile.BuildConfig
import com.biblioflow.mobile.data.SupabaseClientFactory
import com.biblioflow.mobile.data.dto.AvailabilityDto
import com.biblioflow.mobile.data.dto.BookDto
import com.biblioflow.mobile.data.dto.CategoryDto
import com.biblioflow.mobile.data.dto.LoanDto
import com.biblioflow.mobile.data.dto.ReservationDto
import com.biblioflow.mobile.data.dto.SanctionDto
import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.Category
import com.biblioflow.mobile.domain.model.Dashboard
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.LoanStatus
import com.biblioflow.mobile.domain.model.Profile
import com.biblioflow.mobile.domain.model.Reservation
import com.biblioflow.mobile.domain.model.ReservationStatus
import com.biblioflow.mobile.domain.model.Sanction
import com.biblioflow.mobile.domain.model.SanctionStatus
import com.biblioflow.mobile.domain.repository.LibraryRepository as LibraryRepositoryContract
import com.biblioflow.mobile.domain.result.OperationResult
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.auth.auth
import io.github.jan.supabase.postgrest.postgrest
import io.github.jan.supabase.postgrest.query.Columns
import io.github.jan.supabase.postgrest.query.Order
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import java.io.IOException

class SupabaseLibraryRepository(
    private val client: SupabaseClient,
    private val usePendingMemberReadRpcs: Boolean = BuildConfig.USE_PENDING_MEMBER_READ_RPCS,
    private val isConfigured: () -> Boolean = { SupabaseClientFactory.isConfigured },
    private val currentUserId: () -> String? = {
        client.auth.currentSessionOrNull()?.user?.id
    }
) : LibraryRepositoryContract {
    override suspend fun fetchProfile(): OperationResult<Profile> = capture("Load profile") {
        val userId = requireUserId()
        client.postgrest["profiles"]
            .select(Columns.list("id", "full_name", "email", "role", "status")) {
                filter { eq("id", userId) }
            }
            .decodeList<Profile>()
            .singleOrNull()
            ?: error("No profile is available for this account.")
    }

    override suspend fun updateProfileName(fullName: String): OperationResult<Profile> =
        capture("Update profile") {
            val userId = requireUserId()
            val normalizedName = fullName.trim()
            require(normalizedName.isNotEmpty()) { "Full name cannot be blank." }
            client.postgrest["profiles"]
                .update({
                    set("full_name", normalizedName)
                }) {
                    filter { eq("id", userId) }
                    select(Columns.list("id", "full_name", "email", "role", "status"))
                }
                .decodeList<Profile>()
                .singleOrNull()
                ?: error("The profile update was not confirmed by the server.")
        }

    override suspend fun fetchCategories(): OperationResult<List<Category>> =
        capture("Load categories") {
            client.postgrest["categories"]
                .select(Columns.list("id", "name")) {
                    order("name", Order.ASCENDING)
                }
                .decodeList<CategoryDto>()
                .map(CategoryDto::toDomain)
        }

    override suspend fun fetchCatalogPage(
        search: String,
        categoryId: String?,
        page: Int,
        pageSize: Int
    ): OperationResult<List<Book>> = capture("Load catalog") {
        require(page >= 0) { "Page index cannot be negative." }
        require(pageSize in 1..50) { "Page size must be between 1 and 50." }
        val offset = Math.multiplyExact(page, pageSize)
        require(offset <= 100_000) { "Catalog offset exceeds the supported limit." }
        if (usePendingMemberReadRpcs && categoryId == null) {
            val searchTerm = search.trim().takeIf(String::isNotEmpty)
            return@capture client.postgrest.rpc(
                function = "get_member_catalog_page",
                parameters = buildJsonObject {
                    put("p_search", searchTerm?.let(::JsonPrimitive) ?: JsonNull)
                    put("p_limit", pageSize)
                    put("p_offset", offset)
                }
            ).decodeList<BookDto>().map { it.toDomain() }
        }

        val bookColumns = if (usePendingMemberReadRpcs) {
            "id,title,authors,isbn,publisher,publication_year,category_id,language,description,cover_image_url,categories(id,name)"
        } else {
            "id,title,authors,isbn,publisher,publication_year,category_id,language,description,categories(id,name)"
        }
        val records = client.postgrest["books"]
            .select(Columns.raw(bookColumns)) {
                filter {
                    search.trim().takeIf(String::isNotEmpty)?.let { query ->
                        val pattern = "%$query%"
                        or {
                            ilike("title", pattern)
                            ilike("authors", pattern)
                            ilike("isbn", pattern)
                        }
                    }
                    categoryId?.let { eq("category_id", it) }
                }
                order("title", Order.ASCENDING)
                order("id", Order.ASCENDING)
                range(offset.toLong()..(offset + pageSize - 1).toLong())
            }
            .decodeList<BookDto>()

        val bookIds = records.map(BookDto::id)
        val availability = if (usePendingMemberReadRpcs) {
            fetchBulkAvailability(bookIds)
        } else {
            fetchAvailabilityWithProductionRpc(bookIds)
        }
        records.map { record ->
            val count = availability[record.id]
                ?: error("Availability response omitted book ${record.id}.")
            record.toDomain(count)
        }
    }

    override suspend fun fetchBook(bookId: String): OperationResult<Book?> =
        capture("Load book") {
            require(bookId.isNotBlank()) { "Book identifier cannot be blank." }
            val bookColumns = if (usePendingMemberReadRpcs) {
                "id,title,authors,isbn,publisher,publication_year,category_id,language,description,cover_image_url,categories(id,name)"
            } else {
                "id,title,authors,isbn,publisher,publication_year,category_id,language,description,categories(id,name)"
            }
            val record = client.postgrest["books"]
                .select(Columns.raw(bookColumns)) {
                    filter { eq("id", bookId) }
                }
                .decodeList<BookDto>()
                .singleOrNull()
                ?: return@capture null
            val availability = if (usePendingMemberReadRpcs) {
                fetchBulkAvailability(listOf(bookId))
            } else {
                fetchAvailabilityWithProductionRpc(listOf(bookId))
            }
            record.toDomain(
                availability[bookId]
                    ?: error("Availability response omitted book $bookId.")
            )
        }

    override suspend fun fetchDashboard(): OperationResult<Dashboard> =
        capture("Load dashboard") {
            requireUserId()
            client.postgrest.rpc(
                function = "get_user_dashboard",
                parameters = buildJsonObject {}
            ).decodeList<Dashboard>().singleOrNull()
                ?: error("The dashboard response did not contain a result.")
        }

    override suspend fun fetchLoans(): OperationResult<List<Loan>> = capture("Load loans") {
        val userId = requireUserId()
        if (usePendingMemberReadRpcs) {
            client.postgrest.rpc(
                function = "get_member_loans",
                parameters = buildJsonObject {}
            ).decodeList<LoanDto>().map(LoanDto::toDomain)
        } else {
            client.postgrest["loans"]
                .select(
                    Columns.list(
                        "id",
                        "loan_date",
                        "due_date",
                        "return_date",
                        "renewals_count",
                        "status"
                    )
                ) {
                    filter { eq("user_id", userId) }
                    order("due_date", Order.ASCENDING)
                }
                .decodeList<LoanDto>()
                .map(LoanDto::toDomain)
        }
    }

    override suspend fun fetchReservations(): OperationResult<List<Reservation>> =
        capture("Load reservations") {
            val userId = requireUserId()
            client.postgrest["reservations"]
                .select(
                    Columns.raw(
                        "id,book_id,requested_at,pickup_deadline,status,borrower_name,book_title"
                    )
                ) {
                    filter { eq("user_id", userId) }
                    order("requested_at", Order.DESCENDING)
                }
                .decodeList<ReservationDto>()
                .map(ReservationDto::toDomain)
        }

    override suspend fun fetchActiveSanctions(): OperationResult<List<Sanction>> =
        capture("Load sanctions") {
            val userId = requireUserId()
            client.postgrest["sanctions"]
                .select(
                    Columns.list(
                        "id",
                        "loan_id",
                        "start_date",
                        "end_date",
                        "reason",
                        "status",
                        "borrower_name",
                        "book_title"
                    )
                ) {
                    filter {
                        eq("user_id", userId)
                        eq("status", SanctionStatus.ACTIVE.name.lowercase())
                    }
                    order("end_date", Order.ASCENDING)
                }
                .decodeList<SanctionDto>()
                .map(SanctionDto::toDomain)
        }

    override suspend fun reserve(book: Book): OperationResult<Reservation> =
        capture("Reserve book") {
            requireUserId()
            try {
                val reservation = client.postgrest.rpc(
                    function = "create_reservation",
                    parameters = buildJsonObject { put("p_book_id", book.id) }
                ).decodeSingle<ReservationDto>().toDomain()
                check(reservation.bookId == book.id) {
                    "The server returned a reservation for a different book."
                }
                check(reservation.status in setOf(
                    ReservationStatus.PENDING,
                    ReservationStatus.READY_FOR_PICKUP
                )) {
                    "The server did not confirm an active reservation."
                }
                reservation
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: Exception) {
                if (error.isAmbiguousReservationFailure()) {
                    findActiveReservation(book.id)?.let {
                        return@capture it
                    }
                }
                throw error
            }
        }

    override suspend fun cancelReservation(reservation: Reservation): OperationResult<Unit> =
        capture("Cancel reservation") {
            requireUserId()
            try {
                val updated = client.postgrest.rpc(
                    function = "cancel_reservation",
                    parameters = buildJsonObject { put("p_reservation_id", reservation.id) }
                ).decodeSingle<ReservationDto>()
                check(updated.id == reservation.id) {
                    "The server returned a different reservation."
                }
                check(updated.status == ReservationStatus.CANCELLED) {
                    "The server did not confirm reservation cancellation."
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: Exception) {
                val alreadyCancelled = error.message?.contains(
                    "only pending or ready reservations can be cancelled",
                    ignoreCase = true
                ) ?: false
                if (error.isAmbiguousReservationFailure() || alreadyCancelled) {
                    val reservationState = findReservation(reservation.id)
                    if (reservationState?.status == ReservationStatus.CANCELLED) {
                        return@capture Unit
                    }
                }
                throw error
            }
        }

    override suspend fun renewLoan(loan: Loan): OperationResult<Unit> =
        capture("Renew loan") {
            requireUserId()
            try {
                val updated = client.postgrest.rpc(
                    function = "renew_loan",
                    parameters = buildJsonObject { put("p_loan_id", loan.id) }
                ).decodeSingle<LoanDto>().toDomain()
                check(updated.id == loan.id) { "The server returned a different loan." }
                check(
                    updated.status == LoanStatus.ACTIVE &&
                        updated.renewalsCount > loan.renewalsCount &&
                        updated.dueDate != loan.dueDate
                ) {
                    "The server did not confirm the loan renewal."
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: Exception) {
                if (error.isAmbiguousReservationFailure()) {
                    val renewedLoan = (fetchLoans() as? OperationResult.Success)
                        ?.value
                        ?.firstOrNull {
                            it.id == loan.id &&
                                it.status == LoanStatus.ACTIVE &&
                                it.renewalsCount > loan.renewalsCount
                        }
                    if (renewedLoan != null) return@capture Unit
                }
                throw error
            }
        }

    private suspend fun fetchAvailabilityWithProductionRpc(
        bookIds: List<String>
    ): Map<String, Long> = coroutineScope {
        val semaphore = Semaphore(5)
        bookIds.map { bookId ->
            async {
                semaphore.withPermit {
                    val available = client.postgrest.rpc(
                        function = "get_book_availability",
                        parameters = buildJsonObject { put("p_book_id", bookId) }
                    ).decodeAs<Long>()
                    bookId to available
                }
            }
        }.awaitAll().toMap()
    }

    private suspend fun fetchBulkAvailability(bookIds: List<String>): Map<String, Long> {
        if (bookIds.isEmpty()) return emptyMap()
        return client.postgrest.rpc(
            function = "get_books_availability",
            parameters = buildJsonObject {
                put("p_book_ids", buildJsonArray {
                    bookIds.forEach { add(JsonPrimitive(it)) }
                })
            }
        ).decodeList<AvailabilityDto>().associate { it.bookId to it.availableCopies }
    }

    private fun requireUserId(): String =
        currentUserId()
            ?: error("Your session has expired. Sign in again to continue.")

    private suspend fun findActiveReservation(bookId: String): Reservation? =
        (fetchReservations() as? OperationResult.Success)
            ?.value
            ?.firstOrNull {
                it.bookId == bookId &&
                    (it.status == ReservationStatus.PENDING ||
                        it.status == ReservationStatus.READY_FOR_PICKUP)
            }

    private suspend fun findReservation(reservationId: String): Reservation? =
        (fetchReservations() as? OperationResult.Success)
            ?.value
            ?.firstOrNull { it.id == reservationId }

    private suspend fun <T> capture(
        action: String,
        block: suspend () -> T
    ): OperationResult<T> = try {
        check(isConfigured()) {
            "Supabase is not configured. Set SUPABASE_URL and SUPABASE_PUBLISHABLE_KEY in local.properties."
        }
        OperationResult.Success(block())
    } catch (cancelled: CancellationException) {
        throw cancelled
    } catch (error: Exception) {
        OperationResult.Failure(
            "$action failed: ${error.message ?: "Check your connection and try again."}",
            error
        )
    }

}

private fun Throwable.isAmbiguousReservationFailure(): Boolean =
    generateSequence(this) { it.cause }.any { cause ->
        cause is IOException ||
            cause is SerializationException ||
            cause.javaClass.simpleName.contains("timeout", ignoreCase = true)
    }
