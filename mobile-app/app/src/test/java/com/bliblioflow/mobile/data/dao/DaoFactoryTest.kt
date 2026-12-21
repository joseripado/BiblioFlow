package com.biblioflow.mobile.data.dao

import io.github.jan.supabase.createSupabaseClient
import io.github.jan.supabase.postgrest.Postgrest
import io.ktor.client.engine.mock.MockEngine
import org.junit.Assert.assertTrue
import org.junit.Test

class DaoFactoryTest {
    @Test
    fun factoryCreatesEveryDaoWithTheReceivedClient() {
        val client = createSupabaseClient(
            supabaseUrl = "https://unit-test.supabase.co",
            supabaseKey = "unit-test-publishable-key"
        ) {
            httpEngine = MockEngine { error("Unexpected HTTP request.") }
            install(Postgrest)
        }

        val daos = DaoFactory(client, usePendingMemberReadRpcs = false).create()

        assertTrue(daos.profile is SupabaseProfileDao)
        assertTrue(daos.category is SupabaseCategoryDao)
        assertTrue(daos.book is SupabaseBookDao)
        assertTrue(daos.dashboard is SupabaseDashboardDao)
        assertTrue(daos.loan is SupabaseLoanDao)
        assertTrue(daos.reservation is SupabaseReservationDao)
        assertTrue(daos.sanction is SupabaseSanctionDao)
    }
}
