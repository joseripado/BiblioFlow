package com.biblioflow.mobile.data.dto

import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.Category
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.LoanStatus
import com.biblioflow.mobile.domain.model.Reservation
import com.biblioflow.mobile.domain.model.ReservationStatus
import com.biblioflow.mobile.domain.model.Sanction
import com.biblioflow.mobile.domain.model.SanctionStatus
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

@Serializable
internal data class BookDto(
    val id: String,
    val title: String,
    val authors: String,
    val isbn: String,
    val publisher: String? = null,
    @SerialName("publication_year") val publicationYear: Int? = null,
    @SerialName("category_id") val categoryId: String? = null,
    val language: String,
    val description: String? = null,
    @SerialName("cover_image_url") val coverImageUrl: String? = null,
    @SerialName("available_copies") val availableCopies: Long? = null,
    @SerialName("categories") val category: CategoryDto? = null
) {
    fun toDomain(availabilityOverride: Long? = null): Book {
        val resolvedAvailability = availabilityOverride ?: availableCopies
            ?: error("Catalog response is missing availability.")
        return Book(
            id = id,
            title = title,
            authors = authors,
            isbn = isbn,
            publisher = publisher,
            publicationYear = publicationYear,
            categoryId = categoryId,
            language = language,
            description = description,
            availableCopies = resolvedAvailability,
            category = category?.name,
            coverImageUrl = coverImageUrl
        )
    }
}

@Serializable
internal data class CategoryDto(
    val id: String,
    val name: String
) {
    fun toDomain() = Category(id = id, name = name)
}

@Serializable
internal data class AvailabilityDto(
    @SerialName("book_id") val bookId: String,
    @SerialName("available_copies") val availableCopies: Long
)

@Serializable
internal data class LoanDto(
    val id: String,
    @SerialName("loan_date") val loanDate: String,
    @SerialName("due_date") val dueDate: String,
    @SerialName("return_date") val returnDate: String? = null,
    @SerialName("renewals_count") val renewalsCount: Int = 0,
    val status: LoanStatus,
    @SerialName("book_title") val bookTitle: String? = null,
    @SerialName("book_authors") val bookAuthors: String? = null
) {
    fun toDomain() = Loan(
        id = id,
        loanDate = loanDate,
        dueDate = dueDate,
        returnDate = returnDate,
        renewalsCount = renewalsCount,
        status = status,
        bookTitle = bookTitle.orEmpty(),
        bookAuthors = bookAuthors.orEmpty()
    )
}

@Serializable
internal data class ReservationDto(
    val id: String,
    @SerialName("book_id") val bookId: String,
    @SerialName("requested_at") val requestedAt: String,
    @SerialName("pickup_deadline") val pickupDeadline: String? = null,
    val status: ReservationStatus,
    @SerialName("borrower_name") val borrowerName: String = "",
    @SerialName("book_title") val bookTitle: String? = null,
    @SerialName("books") val book: ReservationBookDto? = null
) {
    fun toDomain() = Reservation(
        id = id,
        bookId = bookId,
        requestedAt = requestedAt,
        pickupDeadline = pickupDeadline,
        status = status,
        borrowerName = borrowerName,
        bookTitle = bookTitle ?: book?.title.orEmpty()
    )
}

@Serializable
internal data class ReservationBookDto(val title: String)

@Serializable
internal data class SanctionDto(
    val id: String,
    @SerialName("loan_id") val loanId: String,
    @SerialName("start_date") val startDate: String,
    @SerialName("end_date") val endDate: String,
    val reason: String,
    val status: SanctionStatus,
    @SerialName("borrower_name") val borrowerName: String = "",
    @SerialName("book_title") val bookTitle: String? = null
) {
    fun toDomain() = Sanction(
        id = id,
        loanId = loanId,
        startDate = startDate,
        endDate = endDate,
        reason = reason,
        status = status,
        borrowerName = borrowerName,
        bookTitle = bookTitle
    )
}

