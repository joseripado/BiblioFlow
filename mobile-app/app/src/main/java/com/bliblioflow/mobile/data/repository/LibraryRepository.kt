package com.biblioflow.mobile.data.repository

import com.biblioflow.mobile.BuildConfig
import com.biblioflow.mobile.data.SupabaseClientFactory
import com.biblioflow.mobile.data.dao.DaoFactory
import com.biblioflow.mobile.data.dao.LibraryDaos
import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.Category
import com.biblioflow.mobile.domain.model.Dashboard
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.LoanStatus
import com.biblioflow.mobile.domain.model.Profile
import com.biblioflow.mobile.domain.model.Reservation
import com.biblioflow.mobile.domain.model.ReservationStatus
import com.biblioflow.mobile.domain.model.Sanction
import com.biblioflow.mobile.domain.repository.LibraryRepository as LibraryRepositoryContract
import com.biblioflow.mobile.domain.result.OperationResult
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.auth.auth
import kotlinx.coroutines.CancellationException
import kotlinx.serialization.SerializationException
import java.io.IOException

class SupabaseLibraryRepository(
    private val daos: LibraryDaos,
    private val usePendingMemberReadRpcs: Boolean = BuildConfig.USE_PENDING_MEMBER_READ_RPCS,
    private val isConfigured: () -> Boolean = { SupabaseClientFactory.isConfigured }
) : LibraryRepositoryContract {
    constructor(
        client: SupabaseClient,
        usePendingMemberReadRpcs: Boolean = BuildConfig.USE_PENDING_MEMBER_READ_RPCS,
        isConfigured: () -> Boolean = { SupabaseClientFactory.isConfigured },
        currentUserId: () -> String? = {
            client.auth.currentSessionOrNull()?.user?.id
        }
    ) : this(
        DaoFactory(client, usePendingMemberReadRpcs, currentUserId).create(),
        usePendingMemberReadRpcs,
        isConfigured
    )

    override suspend fun fetchProfile(): OperationResult<Profile> =
        capture("Load profile") { daos.profile.fetchProfile() }

    override suspend fun updateProfileName(fullName: String): OperationResult<Profile> =
        capture("Update profile") { daos.profile.updateProfileName(fullName) }

    override suspend fun fetchCategories(): OperationResult<List<Category>> =
        capture("Load categories") { daos.category.fetchCategories() }

    override suspend fun fetchCatalogPage(
        search: String,
        categoryId: String?,
        page: Int,
        pageSize: Int
    ): OperationResult<List<Book>> =
        capture("Load catalog") {
            daos.book.fetchCatalogPage(search, categoryId, page, pageSize)
        }

    override suspend fun fetchBook(bookId: String): OperationResult<Book?> =
        capture("Load book") { daos.book.fetchBook(bookId) }

    override suspend fun fetchDashboard(): OperationResult<Dashboard> =
        capture("Load dashboard") { daos.dashboard.fetchDashboard() }

    override suspend fun fetchLoans(): OperationResult<List<Loan>> =
        capture("Load loans") { daos.loan.fetchLoans() }

    override suspend fun fetchReservations(): OperationResult<List<Reservation>> =
        capture("Load reservations") { daos.reservation.fetchReservations() }

    override suspend fun fetchActiveSanctions(): OperationResult<List<Sanction>> =
        capture("Load sanctions") { daos.sanction.fetchActiveSanctions() }

    override suspend fun reserve(book: Book): OperationResult<Reservation> =
        capture("Reserve book") {
            try {
                daos.reservation.reserve(book)
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: Exception) {
                if (error.isAmbiguousReservationFailure()) {
                    daos.reservation.fetchReservations()
                        .firstOrNull {
                            it.bookId == book.id &&
                                (it.status == ReservationStatus.PENDING ||
                                    it.status == ReservationStatus.READY_FOR_PICKUP)
                        }?.let { return@capture it }
                }
                throw error
            }
        }

    override suspend fun cancelReservation(reservation: Reservation): OperationResult<Unit> =
        capture("Cancel reservation") {
            try {
                daos.reservation.cancelReservation(reservation)
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: Exception) {
                val alreadyCancelled = error.message?.contains(
                    "only pending or ready reservations can be cancelled",
                    ignoreCase = true
                ) ?: false
                if (error.isAmbiguousReservationFailure() || alreadyCancelled) {
                    daos.reservation.fetchReservations()
                        .firstOrNull { it.id == reservation.id }
                        ?.takeIf { it.status == ReservationStatus.CANCELLED }
                        ?.let { return@capture Unit }
                }
                throw error
            }
        }

    override suspend fun renewLoan(loan: Loan): OperationResult<Unit> =
        capture("Renew loan") {
            try {
                daos.loan.renewLoan(loan)
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (error: Exception) {
                if (error.isAmbiguousReservationFailure()) {
                    daos.loan.fetchLoans()
                        .firstOrNull {
                            it.id == loan.id &&
                                it.status == LoanStatus.ACTIVE &&
                                it.renewalsCount > loan.renewalsCount
                        }?.let { return@capture Unit }
                }
                throw error
            }
        }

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
