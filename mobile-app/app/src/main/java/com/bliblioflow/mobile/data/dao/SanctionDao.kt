package com.biblioflow.mobile.data.dao

import com.biblioflow.mobile.data.dto.SanctionDto
import com.biblioflow.mobile.domain.model.Sanction
import com.biblioflow.mobile.domain.model.SanctionStatus
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.auth.auth
import io.github.jan.supabase.postgrest.postgrest
import io.github.jan.supabase.postgrest.query.Columns
import io.github.jan.supabase.postgrest.query.Order

interface SanctionDao {
    suspend fun fetchActiveSanctions(): List<Sanction>
}

class SupabaseSanctionDao(
    private val client: SupabaseClient,
    private val currentUserId: () -> String? = {
        client.auth.currentSessionOrNull()?.user?.id
    }
) : SanctionDao {
    override suspend fun fetchActiveSanctions(): List<Sanction> {
        val userId = requireUserId()
        return client.postgrest["sanctions"]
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

    private fun requireUserId(): String =
        currentUserId() ?: error("Your session has expired. Sign in again to continue.")
}
