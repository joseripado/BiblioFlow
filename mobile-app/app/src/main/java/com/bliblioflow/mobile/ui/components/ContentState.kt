package com.biblioflow.mobile.ui.components

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp

fun userFacingError(message: String): String {
    val action = message.substringBefore(" failed:")
    if (action == message) {
        return when {
            message.contains("network", ignoreCase = true) ||
                message.contains("timeout", ignoreCase = true) ||
                message.contains("connection", ignoreCase = true) ->
                "Check your internet connection and try again."
            message.contains("session", ignoreCase = true) ||
                message.contains("token", ignoreCase = true) ->
                "Your session may have expired. Please sign in again."
            else -> message
        }
    }

    return when (action) {
        "Load catalog", "Load categories" ->
            "We couldn't load the catalog right now. Check your connection and try again."
        "Load profile", "Load dashboard", "Load loans", "Load reservations", "Load sanctions" ->
            "We couldn't load your library account. Please try again."
        "Sign in" -> "We couldn't sign you in. Check your email and password."
        "Create account" -> "We couldn't create your account. Check your details and try again."
        "Request password reset" ->
            "We couldn't send password reset instructions. Please try again."
        "Open authentication link" ->
            "This authentication link is invalid, expired, or already used. Request a new password reset and try again."
        "Update password" ->
            "We couldn't update your password. Check your connection, or request a new recovery link if this one has expired."
        "Reserve book" -> "We couldn't place that reservation. Please refresh and try again."
        "Cancel reservation" -> "We couldn't cancel that reservation. Please try again."
        "Renew loan" -> "We couldn't renew this loan. Please check with your library."
        else -> "Something went wrong. Please try again."
    }
}

@Composable
fun CenteredMessage(
    message: String,
    modifier: Modifier = Modifier,
    isLoading: Boolean = false
) {
    Box(
        modifier = modifier.fillMaxSize().padding(24.dp),
        contentAlignment = Alignment.Center
    ) {
        Column(
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            if (isLoading) CircularProgressIndicator()
            Text(message, style = MaterialTheme.typography.bodyLarge)
        }
    }
}

@Composable
fun RetryMessage(
    message: String,
    onRetry: () -> Unit,
    modifier: Modifier = Modifier
) {
    Column(
        modifier = modifier.padding(24.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        Text(
            userFacingError(message),
            color = MaterialTheme.colorScheme.error,
            style = MaterialTheme.typography.bodyLarge
        )
        Button(onClick = onRetry) {
            Text("Try again")
        }
    }
}
