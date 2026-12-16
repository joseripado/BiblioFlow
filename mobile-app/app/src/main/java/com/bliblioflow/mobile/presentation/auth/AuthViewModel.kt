package com.biblioflow.mobile.presentation.auth

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.biblioflow.mobile.domain.model.AuthSessionState
import com.biblioflow.mobile.domain.model.User
import com.biblioflow.mobile.domain.repository.AuthRepository
import com.biblioflow.mobile.domain.result.OperationResult
import com.biblioflow.mobile.domain.result.UiState
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.catch
import kotlinx.coroutines.launch

data class AuthFormState(
    val isSubmitting: Boolean = false,
    val errorMessage: String? = null
)

class AuthViewModel(
    private val authRepository: AuthRepository
) : ViewModel() {
    private val _sessionState = MutableStateFlow<UiState<User>>(UiState.Loading)
    val sessionState = _sessionState.asStateFlow()

    private val _formState = MutableStateFlow(AuthFormState())
    val formState = _formState.asStateFlow()

    private val _events = MutableSharedFlow<String>(extraBufferCapacity = 1)
    val events = _events.asSharedFlow()

    private val _passwordRecoveryRequired = MutableStateFlow(false)
    val passwordRecoveryRequired = _passwordRecoveryRequired.asStateFlow()

    private val _isHandlingAuthRedirect = MutableStateFlow(false)
    val isHandlingAuthRedirect = _isHandlingAuthRedirect.asStateFlow()

    fun clearFormError() {
        if (!_formState.value.isSubmitting) _formState.value = AuthFormState()
    }

    init {
        viewModelScope.launch {
            authRepository.sessionState
                .catch { error ->
                    if (error !is Exception || error is CancellationException) throw error
                    val message =
                        "Couldn't restore the saved session. Check your connection and sign in again."
                    _sessionState.value = UiState.Error(message)
                }
                .collect { session ->
                    _sessionState.value = when (session) {
                        AuthSessionState.Restoring -> UiState.Loading
                        AuthSessionState.SignedOut -> UiState.Empty
                        is AuthSessionState.Authenticated -> UiState.Success(session.user)
                        is AuthSessionState.Error -> UiState.Error(session.message)
                    }
                }
        }
    }

    fun signIn(email: String, password: String) {
        if (_formState.value.isSubmitting) return
        val normalizedEmail = email.trim()
        validateEmail(normalizedEmail)?.let { message ->
            _formState.value = AuthFormState(errorMessage = message)
            return
        }
        if (password.isEmpty()) {
            _formState.value = AuthFormState(errorMessage = "Enter your password.")
            return
        }

        _formState.value = AuthFormState(isSubmitting = true)
        viewModelScope.launch {
            when (val result = authRepository.signIn(normalizedEmail, password)) {
                is OperationResult.Success -> {
                    _formState.value = AuthFormState()
                    _events.emit("Signed in successfully.")
                }
                is OperationResult.Failure -> {
                    _formState.value = AuthFormState(errorMessage = result.message)
                }
            }
        }
    }

    fun signUp(fullName: String, email: String, password: String) {
        if (_formState.value.isSubmitting) return
        val normalizedName = fullName.trim()
        val normalizedEmail = email.trim()
        val validationMessage = validateEmail(normalizedEmail)
            ?: when {
                normalizedName.isBlank() -> "Enter your full name."
                password.length < 8 -> "Use a password with at least 8 characters."
                else -> null
            }
        if (validationMessage != null) {
            _formState.value = AuthFormState(errorMessage = validationMessage)
            return
        }

        _formState.value = AuthFormState(isSubmitting = true)
        viewModelScope.launch {
            when (val result = authRepository.signUp(normalizedName, normalizedEmail, password)) {
                is OperationResult.Success -> {
                    _formState.value = AuthFormState()
                    _events.emit("Account created. Check your email if confirmation is required.")
                }
                is OperationResult.Failure -> {
                    _formState.value = AuthFormState(errorMessage = result.message)
                }
            }
        }
    }

    fun requestPasswordReset(email: String) {
        if (_formState.value.isSubmitting) return
        val normalizedEmail = email.trim()
        validateEmail(normalizedEmail)?.let { message ->
            _formState.value = AuthFormState(errorMessage = message)
            return
        }

        _formState.value = AuthFormState(isSubmitting = true)
        viewModelScope.launch {
            when (val result = authRepository.requestPasswordReset(normalizedEmail)) {
                is OperationResult.Success -> {
                    _formState.value = AuthFormState()
                    _events.emit("If the account exists, password reset instructions will be sent.")
                }
                is OperationResult.Failure -> {
                    _formState.value = AuthFormState(errorMessage = result.message)
                }
            }
        }
    }

    suspend fun handleAuthRedirect(url: String) {
        if (_isHandlingAuthRedirect.value) return
        _isHandlingAuthRedirect.value = true
        try {
            when (val result = authRepository.handleAuthRedirect(url)) {
                is OperationResult.Success -> {
                    _formState.value = AuthFormState()
                    _passwordRecoveryRequired.value = result.value
                }
                is OperationResult.Failure -> {
                    val message =
                        "This authentication link is invalid, expired, or already used. Request a new password reset and try again."
                    _formState.value = AuthFormState()
                    _events.emit(message)
                }
            }
        } finally {
            _isHandlingAuthRedirect.value = false
        }
    }

    fun updatePassword(password: String, confirmation: String) {
        if (_formState.value.isSubmitting) return
        when {
            password.length < 8 -> {
                _formState.value = AuthFormState(
                    errorMessage = "Use a password with at least 8 characters."
                )
                return
            }
            password != confirmation -> {
                _formState.value = AuthFormState(errorMessage = "The passwords do not match.")
                return
            }
        }
        _formState.value = AuthFormState(isSubmitting = true)
        viewModelScope.launch {
            when (val result = authRepository.updatePassword(password)) {
                is OperationResult.Success -> {
                    _formState.value = AuthFormState()
                    _passwordRecoveryRequired.value = false
                    _events.emit("Password updated.")
                }
                is OperationResult.Failure -> {
                    val message =
                        "We couldn't update your password. Check your connection, or request a new recovery link if this one has expired."
                    _formState.value = AuthFormState(errorMessage = message)
                }
            }
        }
    }

    fun signOut() {
        if (_formState.value.isSubmitting) return
        _formState.value = AuthFormState(isSubmitting = true)
        viewModelScope.launch {
            val result = authRepository.signOut()
            _formState.value = AuthFormState()
            when (result) {
                is OperationResult.Success -> _events.emit("Signed out.")
                is OperationResult.Failure -> _events.emit(result.message)
            }
        }
    }

    private fun validateEmail(email: String): String? = when {
        email.isEmpty() -> "Enter your email address."
        !EMAIL_ADDRESS.matches(email) -> "Enter a valid email address."
        else -> null
    }

    private companion object {
        val EMAIL_ADDRESS = Regex(
            """^[A-Za-z0-9.!#$%&'*+/=?^_`{|}~-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+$"""
        )
    }
}
