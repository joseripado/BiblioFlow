package com.biblioflow.mobile.data.dao

import com.biblioflow.mobile.domain.model.Profile
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.auth.auth
import io.github.jan.supabase.postgrest.postgrest
import io.github.jan.supabase.postgrest.query.Columns

interface ProfileDao {
    suspend fun fetchProfile(): Profile
    suspend fun updateProfileName(fullName: String): Profile
}

class SupabaseProfileDao(
    private val client: SupabaseClient,
    private val currentUserId: () -> String? = {
        client.auth.currentSessionOrNull()?.user?.id
    }
) : ProfileDao {
    override suspend fun fetchProfile(): Profile {
        val userId = requireUserId()
        return client.postgrest["profiles"]
            .select(Columns.list("id", "full_name", "email", "role", "status")) {
                filter { eq("id", userId) }
            }
            .decodeList<Profile>()
            .singleOrNull()
            ?: error("No profile is available for this account.")
    }

    override suspend fun updateProfileName(fullName: String): Profile {
        val userId = requireUserId()
        val normalizedName = fullName.trim()
        require(normalizedName.isNotEmpty()) { "Full name cannot be blank." }
        return client.postgrest["profiles"]
            .update({
                set("full_name", normalizedName)
            }) {
                filter { eq("id", userId) }
                select(Columns.list("id", "full_name", "email", "role", "status"))
            }
            .decodeList<Profile>()
            .singleOrNull()
            ?: error("The profile update was not confirmed by the server.")
    }

    private fun requireUserId(): String =
        currentUserId() ?: error("Your session has expired. Sign in again to continue.")
}
