package com.biblioflow.mobile.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Logout
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NavHostController
import com.biblioflow.mobile.BuildConfig
import com.biblioflow.mobile.domain.model.Profile
import com.biblioflow.mobile.domain.result.UiState
import com.biblioflow.mobile.presentation.member.MemberViewModel
import com.biblioflow.mobile.ui.components.CenteredMessage
import com.biblioflow.mobile.ui.components.MemberBottomBar
import com.biblioflow.mobile.ui.components.MemberTab
import com.biblioflow.mobile.ui.components.RetryMessage
import com.biblioflow.mobile.ui.components.userFacingError
import com.biblioflow.mobile.ui.navigation.CatalogRoute
import com.biblioflow.mobile.ui.navigation.HomeRoute
import com.biblioflow.mobile.ui.navigation.LoansRoute
import com.biblioflow.mobile.ui.theme.AppSpacing
import com.biblioflow.mobile.ui.theme.ThemeMode

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ProfileScreen(
    viewModel: MemberViewModel,
    navController: NavHostController,
    themeMode: ThemeMode,
    onThemeModeChanged: (ThemeMode) -> Unit,
    onSignOut: () -> Unit,
    onRequestPasswordReset: (String) -> Unit
) {
    val loansState by viewModel.loansState.collectAsStateWithLifecycle()
    val profileUpdateState by viewModel.profileUpdateState.collectAsStateWithLifecycle()
    var editingProfile by remember { mutableStateOf(false) }
    var editedFullName by remember { mutableStateOf("") }
    var confirmSignOut by remember { mutableStateOf(false) }

    LaunchedEffect(profileUpdateState) {
        if (profileUpdateState is UiState.Success) {
            editingProfile = false
            viewModel.clearProfileUpdateState()
        }
    }

    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text("Profile") },
                actions = {
                    IconButton(onClick = viewModel::refresh) {
                        Icon(Icons.Default.Refresh, contentDescription = "Refresh profile")
                    }
                }
            )
        },
        bottomBar = {
            MemberBottomBar(MemberTab.PROFILE) { tab ->
                when (tab) {
                    MemberTab.HOME -> navController.navigate(HomeRoute)
                    MemberTab.EXPLORE -> navController.navigate(CatalogRoute)
                    MemberTab.LIBRARY -> navController.navigate(LoansRoute)
                    MemberTab.PROFILE -> Unit
                }
            }
        }
    ) { padding ->
        when (val state = loansState) {
            UiState.Loading -> CenteredMessage(
                "Loading your profile…",
                modifier = Modifier.padding(padding),
                isLoading = true
            )
            UiState.Empty -> CenteredMessage(
                "Your profile is not available right now.",
                modifier = Modifier.padding(padding)
            )
            is UiState.Error -> RetryMessage(
                message = state.message,
                onRetry = viewModel::refresh,
                modifier = Modifier.padding(padding).fillMaxSize()
            )
            is UiState.Success -> ProfileContent(
                profile = state.value.profile,
                themeMode = themeMode,
                onThemeModeChanged = onThemeModeChanged,
                onEditProfile = {
                    editedFullName = state.value.profile.fullName
                    viewModel.clearProfileUpdateState()
                    editingProfile = true
                },
                onPasswordHelp = {
                    state.value.profile.email?.let(onRequestPasswordReset)
                },
                onSignOut = { confirmSignOut = true },
                modifier = Modifier.padding(padding)
            )
        }
    }

    if (editingProfile) {
        AlertDialog(
            onDismissRequest = {
                if (profileUpdateState !is UiState.Loading) {
                    editingProfile = false
                    viewModel.clearProfileUpdateState()
                }
            },
            title = { Text("Edit your name") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(AppSpacing.small)) {
                    OutlinedTextField(
                        value = editedFullName,
                        onValueChange = { editedFullName = it },
                        label = { Text("Full name") },
                        singleLine = true,
                        enabled = profileUpdateState !is UiState.Loading
                    )
                    (profileUpdateState as? UiState.Error)?.let {
                        Text(
                            userFacingError(it.message),
                            color = MaterialTheme.colorScheme.error
                        )
                    }
                }
            },
            confirmButton = {
                Button(
                    onClick = { viewModel.updateProfileName(editedFullName) },
                    enabled = profileUpdateState !is UiState.Loading
                ) {
                    if (profileUpdateState is UiState.Loading) {
                        CircularProgressIndicator(modifier = Modifier.size(18.dp))
                    } else {
                        Text("Save")
                    }
                }
            },
            dismissButton = {
                TextButton(
                    onClick = {
                        editingProfile = false
                        viewModel.clearProfileUpdateState()
                    },
                    enabled = profileUpdateState !is UiState.Loading
                ) {
                    Text("Cancel")
                }
            }
        )
    }

    if (confirmSignOut) {
        AlertDialog(
            onDismissRequest = { confirmSignOut = false },
            title = { Text("Sign out?") },
            text = { Text("You can sign back in at any time.") },
            confirmButton = {
                Button(
                    onClick = {
                        confirmSignOut = false
                        onSignOut()
                    }
                ) {
                    Icon(Icons.AutoMirrored.Filled.Logout, contentDescription = null)
                    Text("Sign out", modifier = Modifier.padding(start = AppSpacing.small))
                }
            },
            dismissButton = {
                TextButton(onClick = { confirmSignOut = false }) {
                    Text("Stay signed in")
                }
            }
        )
    }
}

@Composable
private fun ProfileContent(
    profile: Profile,
    themeMode: ThemeMode,
    onThemeModeChanged: (ThemeMode) -> Unit,
    onEditProfile: () -> Unit,
    onPasswordHelp: () -> Unit,
    onSignOut: () -> Unit,
    modifier: Modifier = Modifier
) {
    Column(
        modifier = modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(AppSpacing.medium),
        verticalArrangement = Arrangement.spacedBy(AppSpacing.medium)
    ) {
        Card {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(AppSpacing.large),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
            ) {
                val initials = profile.fullName.trim()
                    .split(Regex("\\s+"))
                    .take(2)
                    .mapNotNull(String::firstOrNull)
                    .joinToString("")
                    .ifBlank { "B" }
                androidx.compose.material3.Surface(
                    shape = MaterialTheme.shapes.extraLarge,
                    color = MaterialTheme.colorScheme.primaryContainer,
                    modifier = Modifier.size(76.dp)
                ) {
                    androidx.compose.foundation.layout.Box(
                        contentAlignment = Alignment.Center
                    ) {
                        Text(
                            initials.uppercase(),
                            style = MaterialTheme.typography.headlineSmall,
                            color = MaterialTheme.colorScheme.onPrimaryContainer
                        )
                    }
                }
                Text(profile.fullName, style = MaterialTheme.typography.titleLarge)
                profile.email?.let {
                    Text(
                        it,
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant
                    )
                }
                TextButton(onClick = onEditProfile) { Text("Edit name") }
            }
        }

        Card {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(AppSpacing.medium),
                verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
            ) {
                Text("Account", style = MaterialTheme.typography.titleMedium)
                ProfileInfoRow("Account status", humanize(profile.status))
                Text(
                    "Your library manages account access and borrowing permissions.",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }
        }

        Card {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(AppSpacing.medium),
                verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
            ) {
                Text("Appearance", style = MaterialTheme.typography.titleMedium)
                Text(
                    "Choose a look that feels comfortable. System follows your device setting.",
                    style = MaterialTheme.typography.bodyMedium
                )
                ThemeMode.entries.forEach { mode ->
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        RadioButton(
                            selected = themeMode == mode,
                            onClick = { onThemeModeChanged(mode) }
                        )
                        Text(
                            when (mode) {
                                ThemeMode.SYSTEM -> "System default"
                                ThemeMode.LIGHT -> "Light"
                                ThemeMode.DARK -> "Dark"
                            },
                            modifier = Modifier.padding(start = AppSpacing.small)
                        )
                    }
                }
            }
        }

        Card {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(AppSpacing.medium),
                verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
            ) {
                Text("Security", style = MaterialTheme.typography.titleMedium)
                OutlinedButton(
                    onClick = onPasswordHelp,
                    enabled = profile.email != null,
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Text("Send password reset email")
                }
                Text(
                    "Your borrowing information is available only through your signed-in account.",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }
        }

        Card {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(AppSpacing.medium),
                verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
            ) {
                Text("About BiblioFlow", style = MaterialTheme.typography.titleMedium)
                Text("App version ${BuildConfig.VERSION_NAME}")
                Text(
                    "Your library is the source of truth for your account and lending activity.",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }
        }

        Button(
            onClick = onSignOut,
            modifier = Modifier.fillMaxWidth()
        ) {
            Icon(Icons.AutoMirrored.Filled.Logout, contentDescription = null)
            Text("Sign out", modifier = Modifier.padding(start = AppSpacing.small))
        }
    }
}

@Composable
private fun ProfileInfoRow(label: String, value: String) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween
    ) {
        Text(label, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(value, fontWeight = FontWeight.Medium)
    }
}

private fun humanize(value: String): String =
    value.replace('_', ' ').replaceFirstChar(Char::uppercase)
