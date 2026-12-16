package com.biblioflow.mobile.data.repository

import com.biblioflow.mobile.domain.model.AuthSessionState
import io.github.jan.supabase.auth.status.RefreshFailureCause
import io.github.jan.supabase.auth.status.SessionStatus
import java.io.IOException
import org.junit.Assert.assertEquals
import org.junit.Test

class AuthSessionStatusTest {
    @Test
    fun sdkInitializationIsKeptDistinctFromSignedOut() {
        assertEquals(
            AuthSessionState.Restoring,
            SessionStatus.Initializing.toAuthSessionState()
        )
        assertEquals(
            AuthSessionState.SignedOut,
            SessionStatus.NotAuthenticated().toAuthSessionState()
        )
    }

    @Test
    fun refreshFailureBecomesSafeActionableSessionError() {
        val status = SessionStatus.RefreshFailure(
            RefreshFailureCause.NetworkError(IOException("private SDK detail"))
        )

        assertEquals(
            AuthSessionState.Error(
                "The saved session could not be refreshed because the network is unavailable. Reconnect and try again."
            ),
            status.toAuthSessionState()
        )
    }
}
