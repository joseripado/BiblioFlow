package com.biblioflow.mobile.domain.model

sealed interface AuthSessionState {
    data object Restoring : AuthSessionState
    data object SignedOut : AuthSessionState
    data class Authenticated(val user: User) : AuthSessionState
    data class Error(val message: String) : AuthSessionState
}
