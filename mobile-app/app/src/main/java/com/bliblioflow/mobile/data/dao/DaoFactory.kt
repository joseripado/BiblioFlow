package com.biblioflow.mobile.data.dao

import com.biblioflow.mobile.BuildConfig
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.auth.auth

class DaoFactory(
    private val client: SupabaseClient,
    private val usePendingMemberReadRpcs: Boolean = BuildConfig.USE_PENDING_MEMBER_READ_RPCS,
    private val currentUserId: () -> String? = {
        client.auth.currentSessionOrNull()?.user?.id
    }
) {
    fun create(): LibraryDaos = LibraryDaos(
        profile = SupabaseProfileDao(client, currentUserId),
        category = SupabaseCategoryDao(client),
        book = SupabaseBookDao(client, usePendingMemberReadRpcs),
        dashboard = SupabaseDashboardDao(client, currentUserId),
        loan = SupabaseLoanDao(client, usePendingMemberReadRpcs, currentUserId),
        reservation = SupabaseReservationDao(client, currentUserId),
        sanction = SupabaseSanctionDao(client, currentUserId)
    )
}
