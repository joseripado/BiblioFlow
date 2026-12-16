package com.biblioflow.mobile.data.dto

import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.LoanStatus
import com.biblioflow.mobile.domain.model.ReservationStatus
import com.biblioflow.mobile.domain.model.SanctionStatus
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.decodeFromJsonElement
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Test

class LibraryDtosTest {
    private val json = Json {
        ignoreUnknownKeys = true
        explicitNulls = false
    }

    @Test
    fun bookDtoMapsProductionColumnsAndAggregateAvailability() {
        val dto = json.decodeFromString<BookDto>(
            """
            {
              "id": "book-1",
              "title": "The Library",
              "authors": "A. Writer",
              "isbn": "9780000000001",
              "publication_year": 2024,
              "category_id": "category-1",
              "language": "en",
              "cover_image_url": "https://images.example.test/book-1.jpg",
              "available_copies": 3,
              "categories": {"id": "category-1", "name": "Fiction"}
            }
            """.trimIndent()
        )

        assertEquals(
            Book(
                id = "book-1",
                title = "The Library",
                authors = "A. Writer",
                isbn = "9780000000001",
                publicationYear = 2024,
                categoryId = "category-1",
                language = "en",
                availableCopies = 3,
                category = "Fiction",
                coverImageUrl = "https://images.example.test/book-1.jpg"
            ),
            dto.toDomain()
        )
    }

    @Test
    fun loanDtoDecodesProductionEnumAndDoesNotModelPhysicalIdentifiers() {
        val dto = json.decodeFromString<LoanDto>(
            """
            {
              "id": "loan-1",
              "loan_date": "2026-11-01T10:00:00Z",
              "due_date": "2026-11-15T10:00:00Z",
              "return_date": null,
              "renewals_count": 1,
              "status": "active",
              "book_title": "The Library",
              "book_authors": "A. Writer",
              "copy_id": "must-be-ignored",
              "user_id": "must-be-ignored"
            }
            """.trimIndent()
        )

        assertEquals(LoanStatus.ACTIVE, dto.toDomain().status)
        assertEquals("The Library", dto.toDomain().bookTitle)
        assertFalse(LoanDto.serializer().descriptor.elementNames().contains("copy_id"))
        assertFalse(LoanDto.serializer().descriptor.elementNames().contains("user_id"))
    }

    @Test
    fun reservationDtoMapsPhysicalDisplayColumnsAndStatus() {
        val dto = json.decodeFromString<ReservationDto>(
            """
            {
              "id": "reservation-1",
              "book_id": "book-1",
              "requested_at": "2026-11-01T10:00:00Z",
              "pickup_deadline": null,
              "status": "pending",
              "borrower_name": "A. Reader",
              "book_title": "The Library"
            }
            """.trimIndent()
        )

        assertEquals(ReservationStatus.PENDING, dto.toDomain().status)
        assertEquals("A. Reader", dto.toDomain().borrowerName)
        assertEquals("The Library", dto.toDomain().bookTitle)
    }

    @Test
    fun sanctionDtoMapsDisplayColumnsAndAllowsNoRelatedBook() {
        val dto = json.decodeFromString<SanctionDto>(
            """
            {
              "id": "sanction-1",
              "loan_id": "loan-1",
              "start_date": "2026-11-01T10:00:00Z",
              "end_date": "2026-11-03T10:00:00Z",
              "reason": "Late return",
              "status": "active",
              "borrower_name": "A. Reader",
              "book_title": null
            }
            """.trimIndent()
        )

        assertEquals(SanctionStatus.ACTIVE, dto.toDomain().status)
        assertEquals("A. Reader", dto.toDomain().borrowerName)
        assertEquals(null, dto.toDomain().bookTitle)
    }

    @Test
    fun availabilityDtoUsesDatabaseSnakeCaseNames() {
        val dto = json.decodeFromJsonElement<AvailabilityDto>(
            json.parseToJsonElement(
                """{"book_id":"book-1","available_copies":5}"""
            )
        )

        assertEquals("book-1", dto.bookId)
        assertEquals(5L, dto.availableCopies)
    }
}

private fun kotlinx.serialization.descriptors.SerialDescriptor.elementNames(): List<String> =
    (0 until elementsCount).map(::getElementName)
