package com.biblioflow.mobile.data.dao

import com.biblioflow.mobile.domain.model.Dashboard
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.auth.auth
import io.github.jan.supabase.postgrest.postgrest
import kotlinx.serialization.json.buildJsonObject

interface DashboardDao {
    suspend fun fetchDashboard(): Dashboard
}

class SupabaseDashboardDao(
    private val client: SupabaseClient,
    private val currentUserId: () -> String? = {
        client.auth.currentSessionOrNull()?.user?.id
    }
) : DashboardDao {
    override suspend fun fetchDashboard(): Dashboard {
        currentUserId() ?: error("Your session has expired. Sign in again to continue.")
        return client.postgrest.rpc(
            function = "get_user_dashboard",
            parameters = buildJsonObject {}
        ).decodeList<Dashboard>().singleOrNull()
            ?: error("The dashboard response did not contain a result.")
    }
}
