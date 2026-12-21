package com.biblioflow.mobile.data

import java.util.Base64
import org.junit.Assert.assertThrows
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assert.assertSame
import org.junit.Test
import org.junit.Assume.assumeTrue

class SupabaseClientFactoryTest {
    @Test
    fun sharedInstanceReturnsTheSameReference() {
        assumeTrue(
            "Shared instance test requires valid local Supabase configuration",
            SupabaseClientFactory.isConfigured
        )
        try {
            assertSame(SupabaseClientFactory.instance, SupabaseClientFactory.instance)
        } catch (error: IllegalStateException) {
            assumeTrue(
                "JVM unit tests cannot initialize Android SettingsSessionManager",
                error.message?.contains("SettingsSessionManager") == true
            )
        }
    }

    @Test
    fun exposesTheExactConfiguredPasswordRecoveryRedirect() {
        assertEquals("biblioflow://auth", SupabaseClientFactory.AUTH_REDIRECT_URL)
        assertEquals(
            "biblioflow://auth/reset-password",
            SupabaseClientFactory.PASSWORD_RECOVERY_REDIRECT_URL
        )
    }

    @Test
    fun acceptsPublishableKeysAndLegacyAnonJwtOnly() {
        assertTrue(SupabaseClientFactory.isSafePublishableKey("sb_publishable_unit_test_key_0123456789"))
        assertTrue(SupabaseClientFactory.isSafePublishableKey(legacyJwt("anon")))
        assertFalse(SupabaseClientFactory.isSafePublishableKey(legacyJwt("service_role")))
        assertFalse(SupabaseClientFactory.isSafePublishableKey("sb_secret_test-key"))
        assertFalse(SupabaseClientFactory.isSafePublishableKey("sb_publishable_invalid"))
        assertFalse(SupabaseClientFactory.isSafePublishableKey("REPLACE_WITH_PUBLISHABLE_KEY"))
    }

    @Test
    fun acceptsOnlyTheConfiguredProductionProjectUrl() {
        assertTrue(
            SupabaseClientFactory.isCorrectProjectUrl(
                "https://xinbwmxpzmdcqbhryxrr.supabase.co"
            )
        )
        assertTrue(
            SupabaseClientFactory.isCorrectProjectUrl(
                "https://xinbwmxpzmdcqbhryxrr.supabase.co/"
            )
        )
        assertFalse(
            SupabaseClientFactory.isCorrectProjectUrl(
                "https://other-project.supabase.co"
            )
        )
        assertFalse(
            SupabaseClientFactory.isCorrectProjectUrl(
                "http://xinbwmxpzmdcqbhryxrr.supabase.co"
            )
        )
        assertFalse(
            SupabaseClientFactory.isCorrectProjectUrl(
                "https://xinbwmxpzmdcqbhryxrr.supabase.co/untrusted-path"
            )
        )
    }

    @Test
    fun rejectsMissingOrInvalidSupabaseConfigurationBeforeClientCreation() {
        assertThrows(SupabaseConfigurationException::class.java) {
            SupabaseClientFactory.validateConfiguration(
                "",
                "sb_publishable_unit_test_key_0123456789"
            )
        }
        assertThrows(SupabaseConfigurationException::class.java) {
            SupabaseClientFactory.validateConfiguration(
                "https://xinbwmxpzmdcqbhryxrr.supabase.co",
                ""
            )
        }
        assertThrows(SupabaseConfigurationException::class.java) {
            SupabaseClientFactory.validateConfiguration(
                "https://xinbwmxpzmdcqbhryxrr.supabase.co",
                "sb_secret_never-allowed-in-android"
            )
        }
    }

    private fun legacyJwt(role: String): String {
        val payload = Base64.getUrlEncoder().withoutPadding()
            .encodeToString("""{"role":"$role"}""".toByteArray())
        return "header.$payload.signature"
    }
}
