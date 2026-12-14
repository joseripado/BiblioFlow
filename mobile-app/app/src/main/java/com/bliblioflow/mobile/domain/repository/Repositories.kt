package com.biblioflow.mobile.domain.repository

import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.AuthSessionState
import com.biblioflow.mobile.domain.model.Category
import com.biblioflow.mobile.domain.model.Dashboard
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.Profile
import com.biblioflow.mobile.domain.model.Reservation
import com.biblioflow.mobile.domain.model.Sanction
import com.biblioflow.mobile.domain.model.User
import com.biblioflow.mobile.domain.result.OperationResult
import kotlinx.coroutines.flow.Flow

interface AuthRepository {
    val sessionState: Flow<AuthSessionState>
    suspend fun signIn(email: String, password: String): OperationResult<User>
    suspend fun signUp(fullName: String, email: String, password: String): OperationResult<Unit>
    suspend fun requestPasswordReset(email: String): OperationResult<Unit>
    suspend fun handleAuthRedirect(url: String): OperationResult<Boolean>
    suspend fun updatePassword(password: String): OperationResult<Unit>
    suspend fun signOut(): OperationResult<Unit>
}

interface LibraryRepository {
    suspend fun fetchProfile(): OperationResult<Profile>
    suspend fun updateProfileName(fullName: String): OperationResult<Profile>
    suspend fun fetchCategories(): OperationResult<List<Category>>
    suspend fun fetchCatalogPage(
        search: String,
        categoryId: String?,
        page: Int,
        pageSize: Int
    ): OperationResult<List<Book>>
    suspend fun fetchBook(bookId: String): OperationResult<Book?>
    suspend fun fetchDashboard(): OperationResult<Dashboard>
    suspend fun fetchLoans(): OperationResult<List<Loan>>
    suspend fun fetchReservations(): OperationResult<List<Reservation>>
    suspend fun fetchActiveSanctions(): OperationResult<List<Sanction>>
    suspend fun reserve(book: Book): OperationResult<Reservation>
    suspend fun cancelReservation(reservation: Reservation): OperationResult<Unit>
    suspend fun renewLoan(loan: Loan): OperationResult<Unit>
}
