package com.biblioflow.mobile.data.repository

import com.biblioflow.mobile.data.dao.BookDao
import com.biblioflow.mobile.data.dao.CategoryDao
import com.biblioflow.mobile.data.dao.DashboardDao
import com.biblioflow.mobile.data.dao.LibraryDaos
import com.biblioflow.mobile.data.dao.LoanDao
import com.biblioflow.mobile.data.dao.ProfileDao
import com.biblioflow.mobile.data.dao.ReservationDao
import com.biblioflow.mobile.data.dao.SanctionDao
import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.Category
import com.biblioflow.mobile.domain.model.Dashboard
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.Profile
import com.biblioflow.mobile.domain.model.Reservation
import com.biblioflow.mobile.domain.model.Sanction
import com.biblioflow.mobile.domain.result.OperationResult
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class LibraryRepositoryDaoDelegationTest {
    @Test
    fun repositoryDelegatesProfileReadsAndPreservesSuccess() = runTest {
        val profile = Profile("member-1", "Reader", "reader@example.test", "member", "active")
        var calls = 0
        val repository = repository(
            profile = object : ProfileDao {
                override suspend fun fetchProfile(): Profile {
                    calls++
                    return profile
                }
                override suspend fun updateProfileName(fullName: String): Profile = profile
            }
        )

        val result = repository.fetchProfile()

        assertEquals(1, calls)
        assertEquals(profile, (result as OperationResult.Success).value)
    }

    @Test
    fun repositoryPreservesDaoFailuresAsOperationResultFailure() = runTest {
        val repository = repository(
            profile = object : ProfileDao {
                override suspend fun fetchProfile(): Profile = error("dao unavailable")
                override suspend fun updateProfileName(fullName: String): Profile = error("dao unavailable")
            }
        )

        val result = repository.fetchProfile()

        assertTrue(result is OperationResult.Failure)
        assertTrue((result as OperationResult.Failure).message.contains("dao unavailable"))
    }

    private fun repository(profile: ProfileDao): SupabaseLibraryRepository =
        SupabaseLibraryRepository(
            daos = LibraryDaos(
                profile = profile,
                category = object : CategoryDao {
                    override suspend fun fetchCategories(): List<Category> = emptyList()
                },
                book = object : BookDao {
                    override suspend fun fetchCatalogPage(
                        search: String,
                        categoryId: String?,
                        page: Int,
                        pageSize: Int
                    ): List<Book> = emptyList()
                    override suspend fun fetchBook(bookId: String): Book? = null
                },
                dashboard = object : DashboardDao {
                    override suspend fun fetchDashboard(): Dashboard =
                        Dashboard(0, 0, 0, 0, 0)
                },
                loan = object : LoanDao {
                    override suspend fun fetchLoans(): List<Loan> = emptyList()
                    override suspend fun renewLoan(loan: Loan) = Unit
                },
                reservation = object : ReservationDao {
                    override suspend fun fetchReservations(): List<Reservation> = emptyList()
                    override suspend fun reserve(book: Book): Reservation =
                        error("Not used")
                    override suspend fun cancelReservation(reservation: Reservation) = Unit
                },
                sanction = object : SanctionDao {
                    override suspend fun fetchActiveSanctions(): List<Sanction> = emptyList()
                }
            ),
            isConfigured = { true }
        )
}
