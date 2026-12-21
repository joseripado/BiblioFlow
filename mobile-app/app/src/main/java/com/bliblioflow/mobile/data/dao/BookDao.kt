package com.biblioflow.mobile.data.dao

import com.biblioflow.mobile.data.dto.AvailabilityDto
import com.biblioflow.mobile.data.dto.BookDto
import com.biblioflow.mobile.domain.model.Book
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.postgrest.postgrest
import io.github.jan.supabase.postgrest.query.Columns
import io.github.jan.supabase.postgrest.query.Order
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

interface BookDao {
    suspend fun fetchCatalogPage(search: String, categoryId: String?, page: Int, pageSize: Int): List<Book>
    suspend fun fetchBook(bookId: String): Book?
}

class SupabaseBookDao(
    private val client: SupabaseClient,
    private val usePendingMemberReadRpcs: Boolean
) : BookDao {
    override suspend fun fetchCatalogPage(
        search: String,
        categoryId: String?,
        page: Int,
        pageSize: Int
    ): List<Book> {
        require(page >= 0) { "Page index cannot be negative." }
        require(pageSize in 1..50) { "Page size must be between 1 and 50." }
        val offset = Math.multiplyExact(page, pageSize)
        require(offset <= 100_000) { "Catalog offset exceeds the supported limit." }
        if (usePendingMemberReadRpcs && categoryId == null) {
            val searchTerm = search.trim().takeIf(String::isNotEmpty)
            return client.postgrest.rpc(
                function = "get_member_catalog_page",
                parameters = buildJsonObject {
                    put("p_search", searchTerm?.let(::JsonPrimitive) ?: JsonNull)
                    put("p_limit", pageSize)
                    put("p_offset", offset)
                }
            ).decodeList<BookDto>().map(BookDto::toDomain)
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

        val availability = if (usePendingMemberReadRpcs) {
            fetchBulkAvailability(records.map(BookDto::id))
        } else {
            fetchAvailabilityWithProductionRpc(records.map(BookDto::id))
        }
        return records.map { record ->
            val count = availability[record.id]
                ?: error("Availability response omitted book ${record.id}.")
            record.toDomain(count)
        }
    }

    override suspend fun fetchBook(bookId: String): Book? {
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
            ?: return null
        val availability = if (usePendingMemberReadRpcs) {
            fetchBulkAvailability(listOf(bookId))
        } else {
            fetchAvailabilityWithProductionRpc(listOf(bookId))
        }
        return record.toDomain(
            availability[bookId] ?: error("Availability response omitted book $bookId.")
        )
    }

    private suspend fun fetchAvailabilityWithProductionRpc(bookIds: List<String>): Map<String, Long> =
        coroutineScope {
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
}
