package com.biblioflow.mobile.presentation.startup

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.biblioflow.mobile.data.AppContainer
import com.biblioflow.mobile.data.SupabaseAppContainer
import com.biblioflow.mobile.data.SupabaseConfigurationException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

sealed interface StartupState {
    data object Initializing : StartupState
    data class Ready(val appContainer: AppContainer) : StartupState
    data class Error(val message: String) : StartupState
}

class StartupViewModel(
    private val appContainerFactory: () -> AppContainer,
    private val initializationDispatcher: CoroutineDispatcher
) : ViewModel() {
    constructor() : this(::SupabaseAppContainer, Dispatchers.IO)

    private val _state = MutableStateFlow<StartupState>(StartupState.Initializing)
    val state = _state.asStateFlow()

    private var initializationJob: Job? = null

    fun initialize() {
        if (initializationJob?.isActive == true || _state.value is StartupState.Ready) return

        _state.value = StartupState.Initializing
        initializationJob = viewModelScope.launch {
            try {
                val container = withContext(initializationDispatcher) {
                    appContainerFactory()
                }
                _state.value = StartupState.Ready(container)
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (configurationError: SupabaseConfigurationException) {
                _state.value = StartupState.Error(configurationError.message.orEmpty())
            } catch (_: Exception) {
                _state.value = StartupState.Error(
                    "BiblioFlow couldn't initialize its secure connection. Check your connection and configuration, then retry."
                )
            }
        }
    }

    fun retry() {
        initialize()
    }
}
