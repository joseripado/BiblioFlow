package com.biblioflow.mobile.presentation.auth

import com.biblioflow.mobile.domain.model.User
import com.biblioflow.mobile.domain.model.AuthSessionState
import com.biblioflow.mobile.domain.repository.AuthRepository
import com.biblioflow.mobile.domain.result.OperationResult
import com.biblioflow.mobile.domain.result.UiState
import com.biblioflow.mobile.presentation.MainDispatcherRule
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.withTimeoutOrNull
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import java.io.IOException

@OptIn(ExperimentalCoroutinesApi::class)
class AuthViewModelTest {
    @get:Rule
    val mainDispatcherRule = MainDispatcherRule()

    @Test
    fun sessionStartsLoadingThenReflectsRestoredSession() = runTest(mainDispatcherRule.dispatcher) {
        val repository = FakeAuthRepository()
        val viewModel = AuthViewModel(repository)

        assertEquals(UiState.Loading, viewModel.sessionState.value)
        runCurrent()
        assertEquals(UiState.Loading, viewModel.sessionState.value)

        repository.session.value = AuthSessionState.SignedOut
        runCurrent()
        assertEquals(UiState.Empty, viewModel.sessionState.value)

        val user = User("member-1", "reader@example.test", "Reader")
        repository.session.value = AuthSessionState.Authenticated(user)
        runCurrent()

        assertEquals(UiState.Success(user), viewModel.sessionState.value)
    }

    @Test
    fun sessionRefreshFailureDoesNotMasqueradeAsSignedOut() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository()
            val viewModel = AuthViewModel(repository)

            repository.session.value = AuthSessionState.Error(
                "The saved session could not be refreshed. Please sign in again."
            )
            runCurrent()

            assertEquals(
                UiState.Error("The saved session could not be refreshed. Please sign in again."),
                viewModel.sessionState.value
            )
        }

    @Test
    fun unavailableNetworkDuringSessionRestoreShowsLoginRecoveryError() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository().apply {
                sessionFlow = flow { throw IOException("offline") }
            }
            val viewModel = AuthViewModel(repository)

            runCurrent()

            assertEquals(
                UiState.Error(
                    "Couldn't restore the saved session. Check your connection and sign in again."
                ),
                viewModel.sessionState.value
            )
        }

    @Test
    fun invalidEmailIsRejectedWithoutCallingRepository() = runTest(mainDispatcherRule.dispatcher) {
        val repository = FakeAuthRepository()
        val viewModel = AuthViewModel(repository)

        viewModel.signIn("not-an-email", "secret")

        assertEquals("Enter a valid email address.", viewModel.formState.value.errorMessage)
        assertEquals(0, repository.signInCalls)
    }

    @Test
    fun repositoryFailureBecomesVisibleFormErrorAndClearsLoading() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository().apply {
                signInResult = OperationResult.Failure("Network unavailable")
            }
            val signInGate = CompletableDeferred<Unit>()
            repository.signInGate = signInGate
            val viewModel = AuthViewModel(repository)
            val event = async(start = CoroutineStart.UNDISPATCHED) {
                withTimeoutOrNull(1) { viewModel.events.first() }
            }

            viewModel.signIn("reader@example.test", "secret")
            runCurrent()
            assertTrue(viewModel.formState.value.isSubmitting)
            signInGate.complete(Unit)
            advanceUntilIdle()

            assertFalse(viewModel.formState.value.isSubmitting)
            assertEquals("Network unavailable", viewModel.formState.value.errorMessage)
            assertNull(event.await())
        }

    @Test
    fun duplicateSignInSubmissionsAreIgnoredWhileRequestIsRunning() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository()
            val signInGate = CompletableDeferred<Unit>()
            repository.signInGate = signInGate
            val viewModel = AuthViewModel(repository)

            viewModel.signIn("reader@example.test", "secret")
            viewModel.signIn("reader@example.test", "secret")
            runCurrent()

            assertEquals(1, repository.signInCalls)
            assertTrue(viewModel.formState.value.isSubmitting)
            signInGate.complete(Unit)
            advanceUntilIdle()
            assertFalse(viewModel.formState.value.isSubmitting)
        }

    @Test
    fun signupAndPasswordResetValidateInputBeforeNetworkCalls() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository()
            val viewModel = AuthViewModel(repository)

            viewModel.signUp("  ", "reader@example.test", "short")
            assertEquals("Enter your full name.", viewModel.formState.value.errorMessage)
            assertEquals(0, repository.signUpCalls)

            viewModel.requestPasswordReset("bad address")
            assertEquals("Enter a valid email address.", viewModel.formState.value.errorMessage)
            assertEquals(0, repository.resetCalls)
            assertNull(repository.lastResetEmail)
        }

    @Test
    fun recoveryRedirectEnablesThePasswordResetFlow() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository().apply {
                redirectResult = OperationResult.Success(true)
            }
            val viewModel = AuthViewModel(repository)

            viewModel.handleAuthRedirect("biblioflow://auth/reset-password#token")
            advanceUntilIdle()

            assertTrue(viewModel.passwordRecoveryRequired.value)
            assertFalse(viewModel.isHandlingAuthRedirect.value)
            assertNull(viewModel.formState.value.errorMessage)
        }

    @Test
    fun navigationRemainsBlockedUntilRecoveryCallbackHasBeenProcessed() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository().apply {
                redirectGate = CompletableDeferred()
                redirectResult = OperationResult.Success(true)
            }
            val viewModel = AuthViewModel(repository)

            val callback = async {
                viewModel.handleAuthRedirect("biblioflow://auth/reset-password#token")
            }
            runCurrent()

            assertTrue(viewModel.isHandlingAuthRedirect.value)
            assertFalse(viewModel.passwordRecoveryRequired.value)

            repository.redirectGate?.complete(Unit)
            callback.await()

            assertFalse(viewModel.isHandlingAuthRedirect.value)
            assertTrue(viewModel.passwordRecoveryRequired.value)
        }

    @Test
    fun signupRedirectDoesNotEnterPasswordResetFlow() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository().apply {
                redirectResult = OperationResult.Success(false)
            }
            val viewModel = AuthViewModel(repository)

            viewModel.handleAuthRedirect("biblioflow://auth#token")
            advanceUntilIdle()

            assertFalse(viewModel.passwordRecoveryRequired.value)
        }

    @Test
    fun invalidOrExpiredRecoveryLinkShowsSafeActionableError() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository().apply {
                redirectResult = OperationResult.Failure("sensitive SDK detail")
            }
            val viewModel = AuthViewModel(repository)
            val event = async(start = CoroutineStart.UNDISPATCHED) {
                viewModel.events.first()
            }

            viewModel.handleAuthRedirect("biblioflow://auth/reset-password")
            advanceUntilIdle()

            assertFalse(viewModel.passwordRecoveryRequired.value)
            assertFalse(viewModel.isHandlingAuthRedirect.value)
            assertEquals(
                "This authentication link is invalid, expired, or already used. Request a new password reset and try again.",
                event.await()
            )
            assertNull(viewModel.formState.value.errorMessage)
        }

    @Test
    fun passwordUpdateRequiresMatchingConfirmationBeforeCallingRepository() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository()
            val viewModel = AuthViewModel(repository)

            viewModel.updatePassword("new-password", "different-password")
            advanceUntilIdle()

            assertEquals("The passwords do not match.", viewModel.formState.value.errorMessage)
            assertEquals(0, repository.passwordUpdateCalls)
        }

    @Test
    fun successfulPasswordUpdateClearsRecoveryRequirement() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository().apply {
                redirectResult = OperationResult.Success(true)
            }
            val viewModel = AuthViewModel(repository)

            viewModel.handleAuthRedirect("biblioflow://auth/reset-password#token")
            advanceUntilIdle()
            assertTrue(viewModel.passwordRecoveryRequired.value)

            viewModel.updatePassword("new-password", "new-password")
            advanceUntilIdle()

            assertFalse(viewModel.passwordRecoveryRequired.value)
            assertFalse(viewModel.formState.value.isSubmitting)
            assertEquals(1, repository.passwordUpdateCalls)
        }

    @Test
    fun failedPasswordUpdateKeepsRecoveryFlowAndShowsSafeError() =
        runTest(mainDispatcherRule.dispatcher) {
            val repository = FakeAuthRepository().apply {
                redirectResult = OperationResult.Success(true)
                passwordUpdateResult = OperationResult.Failure("expired token details")
            }
            val viewModel = AuthViewModel(repository)

            viewModel.handleAuthRedirect("biblioflow://auth/reset-password#token")
            advanceUntilIdle()
            viewModel.updatePassword("new-password", "new-password")
            advanceUntilIdle()

            assertTrue(viewModel.passwordRecoveryRequired.value)
            assertFalse(viewModel.formState.value.isSubmitting)
            assertEquals(
                "We couldn't update your password. Check your connection, or request a new recovery link if this one has expired.",
                viewModel.formState.value.errorMessage
            )
        }
}

private class FakeAuthRepository : AuthRepository {
    val session = MutableStateFlow<AuthSessionState>(AuthSessionState.Restoring)
    var sessionFlow: Flow<AuthSessionState> = session
    var signInCalls = 0
    var signUpCalls = 0
    var resetCalls = 0
    var lastResetEmail: String? = null
    var passwordUpdateCalls = 0
    var redirectGate: CompletableDeferred<Unit>? = null
    var signInGate: CompletableDeferred<Unit>? = null
    var signInResult: OperationResult<User> = OperationResult.Failure("not configured")
    var redirectResult: OperationResult<Boolean> = OperationResult.Success(true)
    var passwordUpdateResult: OperationResult<Unit> = OperationResult.Success(Unit)

    override val sessionState: Flow<AuthSessionState> get() = sessionFlow

    override suspend fun signIn(email: String, password: String): OperationResult<User> {
        signInCalls++
        signInGate?.await()
        return signInResult
    }

    override suspend fun signUp(
        fullName: String,
        email: String,
        password: String
    ): OperationResult<Unit> {
        signUpCalls++
        return OperationResult.Success(Unit)
    }

    override suspend fun requestPasswordReset(email: String): OperationResult<Unit> {
        resetCalls++
        lastResetEmail = email
        return OperationResult.Success(Unit)
    }

    override suspend fun handleAuthRedirect(url: String): OperationResult<Boolean> {
        redirectGate?.await()
        return redirectResult
    }

    override suspend fun updatePassword(password: String): OperationResult<Unit> {
        passwordUpdateCalls++
        return passwordUpdateResult
    }

    override suspend fun signOut(): OperationResult<Unit> = OperationResult.Success(Unit)
}
