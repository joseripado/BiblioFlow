package com.biblioflow.mobile

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.core.content.edit
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.biblioflow.mobile.presentation.auth.AuthViewModel
import com.biblioflow.mobile.presentation.member.MemberViewModel
import com.biblioflow.mobile.presentation.startup.StartupState
import com.biblioflow.mobile.presentation.startup.StartupViewModel
import com.biblioflow.mobile.ui.navigation.BiblioFlowNavigation
import com.biblioflow.mobile.ui.theme.BiblioFlowTheme
import com.biblioflow.mobile.ui.theme.ThemeMode
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

class MainActivity : ComponentActivity() {
    private lateinit var startupViewModel: StartupViewModel
    private var themeMode by mutableStateOf(ThemeMode.SYSTEM)
    private var pendingAuthRedirect by mutableStateOf<String?>(null)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        startupViewModel = ViewModelProvider(this)[StartupViewModel::class.java]
        pendingAuthRedirect = intent?.data
            ?.takeIf(::isBiblioFlowAuthRedirect)
            ?.toString()

        setContent {
            val startupState by startupViewModel.state.collectAsStateWithLifecycle()

            LaunchedEffect(startupViewModel) {
                startupViewModel.initialize()
            }
            LaunchedEffect(Unit) {
                themeMode = withContext(Dispatchers.IO) { loadThemeMode() }
            }

            BiblioFlowTheme(themeMode) {
                when (val state = startupState) {
                    StartupState.Initializing -> StartupLoadingScreen()
                    is StartupState.Error -> StartupErrorScreen(
                        message = state.message,
                        onRetry = startupViewModel::retry
                    )
                    is StartupState.Ready -> {
                        val authViewModel = remember(state.appContainer) {
                            ViewModelProvider(this@MainActivity, state.appContainer.authViewModelFactory)
                                .get(AuthViewModel::class.java)
                        }
                        val memberViewModel = remember(state.appContainer) {
                            ViewModelProvider(this@MainActivity, state.appContainer.memberViewModelFactory)
                                .get(MemberViewModel::class.java)
                        }
                        val redirect = pendingAuthRedirect

                        LaunchedEffect(authViewModel, redirect) {
                            if (redirect != null) {
                                authViewModel.handleAuthRedirect(redirect)
                                if (pendingAuthRedirect == redirect) {
                                    pendingAuthRedirect = null
                                }
                            }
                        }

                        BiblioFlowNavigation(
                            authViewModel = authViewModel,
                            memberViewModel = memberViewModel,
                            themeMode = themeMode,
                            onThemeModeChanged = ::saveThemeMode,
                            authRedirectPending = redirect != null
                        )
                    }
                }
            }
        }
    }

    override fun onNewIntent(intent: android.content.Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        pendingAuthRedirect = intent.data
            ?.takeIf(::isBiblioFlowAuthRedirect)
            ?.toString()
    }

    private fun isBiblioFlowAuthRedirect(uri: android.net.Uri): Boolean =
        uri.scheme == "biblioflow" && uri.host == "auth"

    private fun loadThemeMode(): ThemeMode {
        val savedValue = getSharedPreferences(PREFERENCES_NAME, MODE_PRIVATE)
            .getString(THEME_MODE_KEY, ThemeMode.SYSTEM.preferenceValue)
        return ThemeMode.entries.firstOrNull { it.preferenceValue == savedValue }
            ?: ThemeMode.SYSTEM
    }

    private fun saveThemeMode(mode: ThemeMode) {
        themeMode = mode
        getSharedPreferences(PREFERENCES_NAME, MODE_PRIVATE)
            .edit {
                putString(THEME_MODE_KEY, mode.preferenceValue)
            }
    }

    private companion object {
        const val PREFERENCES_NAME = "biblioflow_preferences"
        const val THEME_MODE_KEY = "theme_mode"
    }
}

@androidx.compose.runtime.Composable
private fun StartupLoadingScreen() {
    Column(
        modifier = Modifier.fillMaxSize().padding(24.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.Center
    ) {
        CircularProgressIndicator()
        Text(
            text = "Preparing your secure library connection…",
            modifier = Modifier.padding(top = 16.dp),
            style = MaterialTheme.typography.bodyLarge
        )
    }
}

@androidx.compose.runtime.Composable
private fun StartupErrorScreen(message: String, onRetry: () -> Unit) {
    Column(
        modifier = Modifier.fillMaxSize().padding(24.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.Center
    ) {
        Text(
            text = message,
            color = MaterialTheme.colorScheme.error,
            style = MaterialTheme.typography.bodyLarge
        )
        Button(
            onClick = onRetry,
            modifier = Modifier.padding(top = 16.dp)
        ) {
            Text("Retry")
        }
    }
}
