package com.biblioflow.mobile.data.dao

import com.biblioflow.mobile.data.dto.ReservationDto
import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.Reservation
import com.biblioflow.mobile.domain.model.ReservationStatus
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.auth.auth
import io.github.jan.supabase.postgrest.postgrest
import io.github.jan.supabase.postgrest.query.Columns
import io.github.jan.supabase.postgrest.query.Order
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

interface ReservationDao {
    suspend fun fetchReservations(): List<Reservation>
    suspend fun reserve(book: Book): Reservation
    suspend fun cancelReservation(reservation: Reservation)
}

class SupabaseReservationDao(
    private val client: SupabaseClient,
    private val currentUserId: () -> String? = {
        client.auth.currentSessionOrNull()?.user?.id
    }
) : ReservationDao {
    override suspend fun fetchReservations(): List<Reservation> {
        val userId = requireUserId()
        return client.postgrest["reservations"]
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

    override suspend fun reserve(book: Book): Reservation {
        requireUserId()
        val reservation = client.postgrest.rpc(
            function = "create_reservation",
            parameters = buildJsonObject { put("p_book_id", book.id) }
        ).decodeSingle<ReservationDto>().toDomain()
        check(reservation.bookId == book.id) {
            "The server returned a reservation for a different book."
        }
        check(
            reservation.status in setOf(
                ReservationStatus.PENDING,
                ReservationStatus.READY_FOR_PICKUP
            )
        ) {
            "The server did not confirm an active reservation."
        }
        return reservation
    }

    override suspend fun cancelReservation(reservation: Reservation) {
        requireUserId()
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
    }

    private fun requireUserId(): String =
        currentUserId() ?: error("Your session has expired. Sign in again to continue.")
}
