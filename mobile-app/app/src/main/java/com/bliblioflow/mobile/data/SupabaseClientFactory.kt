package com.biblioflow.mobile.data

import com.biblioflow.mobile.BuildConfig
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.auth.Auth
import io.github.jan.supabase.createSupabaseClient
import io.github.jan.supabase.postgrest.Postgrest
import io.github.jan.supabase.serializer.KotlinXSerializer
import io.ktor.client.engine.cio.CIO
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import java.util.Base64
import java.net.URI
import kotlin.time.Duration.Companion.seconds

class SupabaseConfigurationException(message: String) : IllegalStateException(message)

object SupabaseClientFactory {
    const val AUTH_REDIRECT_URL = "biblioflow://auth"
    const val PASSWORD_RECOVERY_REDIRECT_URL = "$AUTH_REDIRECT_URL/reset-password"

    // Sharing one SupabaseClient keeps Auth and PostgREST configuration/session state in one runtime instance.
    val instance: SupabaseClient by lazy { create() }

    val isConfigured: Boolean
        get() = isCorrectProjectUrl(BuildConfig.SUPABASE_URL) &&
            isSafePublishableKey(BuildConfig.SUPABASE_PUBLISHABLE_KEY)

    fun create(): SupabaseClient {
        validateConfiguration(BuildConfig.SUPABASE_URL, BuildConfig.SUPABASE_PUBLISHABLE_KEY)
        return createSupabaseClient(
            supabaseUrl = BuildConfig.SUPABASE_URL,
            supabaseKey = BuildConfig.SUPABASE_PUBLISHABLE_KEY
        ) {
            httpEngine = CIO.create()
            requestTimeout = 20.seconds
            defaultSerializer = KotlinXSerializer(Json {
                ignoreUnknownKeys = true
                explicitNulls = false
            })
            install(Auth) {
                scheme = "biblioflow"
                host = "auth"
                defaultRedirectUrl = AUTH_REDIRECT_URL
                autoLoadFromStorage = true
                autoSaveToStorage = true
                alwaysAutoRefresh = true
            }
            install(Postgrest)
        }
    }

    internal fun validateConfiguration(url: String, key: String) {
        if (!isCorrectProjectUrl(url)) {
            throw SupabaseConfigurationException(
                "Supabase URL is missing or invalid. Check SUPABASE_URL in local.properties."
            )
        }
        if (!isSafePublishableKey(key)) {
            throw SupabaseConfigurationException(
                "Supabase publishable key is missing or invalid. Check SUPABASE_PUBLISHABLE_KEY in local.properties."
            )
        }
    }

    internal fun isSafePublishableKey(key: String): Boolean {
        if (PUBLISHABLE_KEY.matches(key)) return true
        if (key.startsWith("sb_secret_")) return false

        val payload = key.split('.').getOrNull(1) ?: return false
        return try {
            val decoded = Base64.getUrlDecoder().decode(payload).toString(Charsets.UTF_8)
            Json.parseToJsonElement(decoded).jsonObject["role"]?.jsonPrimitive?.content == "anon"
        } catch (_: IllegalArgumentException) {
            false
        } catch (_: SerializationException) {
            false
        }
    }

    internal fun isCorrectProjectUrl(url: String): Boolean = try {
        val uri = URI(url)
        uri.scheme.equals("https", ignoreCase = true) &&
            uri.host.equals(PROJECT_HOST, ignoreCase = true) &&
            (uri.port == -1 || uri.port == 443) &&
            (uri.path.isNullOrEmpty() || uri.path == "/") &&
            uri.userInfo == null &&
            uri.query == null &&
            uri.fragment == null
    } catch (_: java.net.URISyntaxException) {
        false
    }

    private const val PROJECT_HOST = "xinbwmxpzmdcqbhryxrr.supabase.co"
    private val PUBLISHABLE_KEY = Regex("""^sb_publishable_[A-Za-z0-9_-]{20,}$""")
}
