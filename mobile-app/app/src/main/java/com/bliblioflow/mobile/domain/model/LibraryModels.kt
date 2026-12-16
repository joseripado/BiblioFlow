package com.biblioflow.mobile.domain.model

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

@Serializable
data class User(
    val id: String,
    val email: String?,
    @SerialName("full_name") val fullName: String
)

@Serializable
data class Book(
    val id: String,
    val title: String,
    val authors: String,
    val isbn: String,
    val publisher: String? = null,
    @SerialName("publication_year") val publicationYear: Int? = null,
    @SerialName("category_id") val categoryId: String? = null,
    val language: String,
    val description: String? = null,
    @SerialName("available_copies") val availableCopies: Long = 0,
    val category: String? = null,
    @SerialName("cover_image_url") val coverImageUrl: String? = null
)

@Serializable
data class Category(
    val id: String,
    val name: String
)

@Serializable
data class Profile(
    val id: String,
    @SerialName("full_name") val fullName: String,
    val email: String?,
    val role: String,
    val status: String
)

@Serializable
data class Loan(
    val id: String,
    @SerialName("loan_date") val loanDate: String,
    @SerialName("due_date") val dueDate: String,
    @SerialName("return_date") val returnDate: String? = null,
    @SerialName("renewals_count") val renewalsCount: Int = 0,
    val status: LoanStatus,
    @SerialName("book_title") val bookTitle: String = "",
    @SerialName("book_authors") val bookAuthors: String = ""
)

@Serializable
enum class LoanStatus {
    @SerialName("active") ACTIVE,
    @SerialName("overdue") OVERDUE,
    @SerialName("returned") RETURNED
}

@Serializable
data class Reservation(
    val id: String,
    @SerialName("book_id") val bookId: String,
    @SerialName("requested_at") val requestedAt: String,
    @SerialName("pickup_deadline") val pickupDeadline: String? = null,
    val status: ReservationStatus,
    @SerialName("borrower_name") val borrowerName: String = "",
    @SerialName("book_title") val bookTitle: String = ""
)

@Serializable
enum class ReservationStatus {
    @SerialName("pending") PENDING,
    @SerialName("ready_for_pickup") READY_FOR_PICKUP,
    @SerialName("completed") COMPLETED,
    @SerialName("expired") EXPIRED,
    @SerialName("cancelled") CANCELLED
}

@Serializable
data class Sanction(
    val id: String,
    @SerialName("loan_id") val loanId: String,
    @SerialName("start_date") val startDate: String,
    @SerialName("end_date") val endDate: String,
    val reason: String,
    val status: SanctionStatus,
    @SerialName("borrower_name") val borrowerName: String = "",
    @SerialName("book_title") val bookTitle: String? = null
)

@Serializable
enum class SanctionStatus {
    @SerialName("active") ACTIVE,
    @SerialName("expired") EXPIRED,
    @SerialName("cancelled") CANCELLED
}

@Serializable
data class Dashboard(
    @SerialName("active_loans") val activeLoans: Int,
    @SerialName("overdue_loans") val overdueLoans: Int,
    @SerialName("pending_reservations") val pendingReservations: Int,
    @SerialName("ready_pickups") val readyPickups: Int,
    @SerialName("active_sanctions") val activeSanctions: Int
)
