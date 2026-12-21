package com.biblioflow.mobile.data.dao

import io.github.jan.supabase.createSupabaseClient
import io.github.jan.supabase.postgrest.Postgrest
import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.respond
import io.ktor.http.HttpHeaders
import io.ktor.http.headersOf
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class DaosTest {
    @Test
    fun categoryDaoConvertsDtoResultsAndHandlesEmptyResponses() = runTest {
        val populated = categoryDao(
            MockEngine {
                respond(
                    """[{"id":"category-1","name":"Fiction"}]""",
                    headers = headersOf(HttpHeaders.ContentType, "application/json")
                )
            }
        ).fetchCategories()
        assertEquals("Fiction", populated.single().name)

        val empty = categoryDao(
            MockEngine {
                respond("[]", headers = headersOf(HttpHeaders.ContentType, "application/json"))
            }
        ).fetchCategories()
        assertTrue(empty.isEmpty())
    }

    @Test
    fun profileDaoConvertsTheSelectedProfile() = runTest {
        val client = createSupabaseClient(
            supabaseUrl = "https://unit-test.supabase.co",
            supabaseKey = "unit-test-publishable-key"
        ) {
            httpEngine = MockEngine {
                respond(
                    """[{"id":"member-1","full_name":"Reader","email":"reader@example.test","role":"member","status":"active"}]""",
                    headers = headersOf(HttpHeaders.ContentType, "application/json")
                )
            }
            install(Postgrest)
        }

        val profile = SupabaseProfileDao(client) { "member-1" }.fetchProfile()

        assertEquals("member-1", profile.id)
        assertEquals("Reader", profile.fullName)
    }

    private fun categoryDao(engine: MockEngine): CategoryDao {
        val client = createSupabaseClient(
            supabaseUrl = "https://unit-test.supabase.co",
            supabaseKey = "unit-test-publishable-key"
        ) {
            httpEngine = engine
            install(Postgrest)
        }
        return SupabaseCategoryDao(client)
    }
}
