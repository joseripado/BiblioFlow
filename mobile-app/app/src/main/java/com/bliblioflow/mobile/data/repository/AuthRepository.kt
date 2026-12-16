package com.biblioflow.mobile.data.repository

import com.biblioflow.mobile.data.SupabaseClientFactory
import com.biblioflow.mobile.domain.model.AuthSessionState
import com.biblioflow.mobile.domain.model.User
import com.biblioflow.mobile.domain.repository.AuthRepository
import com.biblioflow.mobile.domain.result.OperationResult
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.auth.auth
import io.github.jan.supabase.auth.parseSessionFromUrl
import io.github.jan.supabase.auth.providers.builtin.Email
import io.github.jan.supabase.auth.status.RefreshFailureCause
import io.github.jan.supabase.auth.status.SessionStatus
import io.github.jan.supabase.auth.user.UserInfo
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.map
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

class SupabaseAuthRepository(
    private val client: SupabaseClient
) : AuthRepository {
    override val sessionState: Flow<AuthSessionState> =
        client.auth.sessionStatus.map { it.toAuthSessionState() }

    override suspend fun signIn(email: String, password: String): OperationResult<User> =
        capture("Sign in") {
            requireConfigured()
            client.auth.signInWith(Email) {
                this.email = email
                this.password = password
            }
            client.auth.currentUserOrNull()?.toDomain()
                ?: error("Sign-in completed without an authenticated user.")
        }

    override suspend fun signUp(
        fullName: String,
        email: String,
        password: String
    ): OperationResult<Unit> = capture("Create account") {
        requireConfigured()
        client.auth.signUpWith(Email) {
            this.email = email
            this.password = password
            data = buildJsonObject { put("full_name", fullName) }
        }
    }

    override suspend fun requestPasswordReset(email: String): OperationResult<Unit> =
        capture("Request password reset") {
            requireConfigured()
            client.auth.resetPasswordForEmail(
                email,
                SupabaseClientFactory.PASSWORD_RECOVERY_REDIRECT_URL
            )
        }

    override suspend fun handleAuthRedirect(url: String): OperationResult<Boolean> =
        capture("Open authentication link") {
            requireConfigured()
            val session = client.auth.parseSessionFromUrl(url)
            val isPasswordRecovery = session.type == "recovery"
            check(isPasswordRecovery || session.type == "signup") {
                "This authentication link type is not supported."
            }
            client.auth.importSession(session)
            isPasswordRecovery
        }

    override suspend fun updatePassword(password: String): OperationResult<Unit> =
        capture("Update password") {
            requireConfigured()
            check(client.auth.currentSessionOrNull() != null) {
                "The recovery link has expired. Request a new password reset."
            }
            client.auth.updateUser {
                this.password = password
            }.let { }
        }

    override suspend fun signOut(): OperationResult<Unit> = capture("Sign out") {
        requireConfigured()
        client.auth.signOut()
    }

    private fun requireConfigured() {
        check(SupabaseClientFactory.isConfigured) {
            "Supabase is not configured. Set SUPABASE_URL and SUPABASE_PUBLISHABLE_KEY in local.properties."
        }
    }

    private suspend fun <T> capture(
        action: String,
        block: suspend () -> T
    ): OperationResult<T> =
        try {
            OperationResult.Success(block())
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (error: Exception) {
            OperationResult.Failure("$action failed: ${error.message ?: "Check your connection and try again."}", error)
        }

}

internal fun SessionStatus.toAuthSessionState(): AuthSessionState = when (this) {
    SessionStatus.Initializing -> AuthSessionState.Restoring
    is SessionStatus.Authenticated -> session.user?.toDomain()
        ?.let { AuthSessionState.Authenticated(it) }
        ?: AuthSessionState.SignedOut
    is SessionStatus.NotAuthenticated -> AuthSessionState.SignedOut
    is SessionStatus.RefreshFailure -> AuthSessionState.Error(
        if (cause is RefreshFailureCause.NetworkError) {
            "The saved session could not be refreshed because the network is unavailable. Reconnect and try again."
        } else {
            "The saved session could not be refreshed. Please sign in again."
        }
    )
}

private fun UserInfo.toDomain() = User(
    id = id,
    email = email,
    fullName = userMetadata?.get("full_name")?.toString()?.trim('"')
        ?.ifBlank { null }
        ?: email?.substringBefore('@')?.ifBlank { null }
        ?: "Member"
)
