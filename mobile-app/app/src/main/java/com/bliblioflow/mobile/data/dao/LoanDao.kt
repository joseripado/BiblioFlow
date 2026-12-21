package com.biblioflow.mobile.data.dao

import com.biblioflow.mobile.data.dto.LoanDto
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.LoanStatus
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.auth.auth
import io.github.jan.supabase.postgrest.postgrest
import io.github.jan.supabase.postgrest.query.Columns
import io.github.jan.supabase.postgrest.query.Order
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

interface LoanDao {
    suspend fun fetchLoans(): List<Loan>
    suspend fun renewLoan(loan: Loan)
}

class SupabaseLoanDao(
    private val client: SupabaseClient,
    private val usePendingMemberReadRpcs: Boolean,
    private val currentUserId: () -> String? = {
        client.auth.currentSessionOrNull()?.user?.id
    }
) : LoanDao {
    override suspend fun fetchLoans(): List<Loan> {
        val userId = requireUserId()
        return if (usePendingMemberReadRpcs) {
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

    override suspend fun renewLoan(loan: Loan) {
        requireUserId()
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
    }

    private fun requireUserId(): String =
        currentUserId() ?: error("Your session has expired. Sign in again to continue.")
}
