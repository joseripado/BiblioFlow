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
    val detail = if (action == message) message else message.substringAfter(" failed:").trim()
    val normalizedDetail = detail.lowercase()

    if (normalizedDetail.containsAny(
            "network",
            "timeout",
            "timed out",
            "unable to resolve host",
            "failed to connect",
            "connection refused",
            "connection reset",
            "no address associated",
            "offline"
        )
    ) {
        return "Connection error. Please check your internet connection and try again."
    }

    if (normalizedDetail.containsAny(
            "session has expired",
            "jwt expired",
            "token expired",
            "refresh token",
            "authentication required",
            "session has no authenticated user"
        )
    ) {
        return "Your session has expired. Please sign in again."
    }

    if (normalizedDetail.containsAny(
            "permission denied",
            "not authorized",
            "you cannot cancel this reservation",
            "you cannot renew this loan",
            "you cannot view another user dashboard",
            "only authenticated librarians or admins",
            "42501"
        )
    ) {
        return "You do not have permission to perform this action."
    }

    when {
        normalizedDetail.contains("there is already an active reservation") ->
            return "You already have an active reservation for this book."
        normalizedDetail.contains("account has an active sanction") ||
            (normalizedDetail.contains("sanction") &&
                normalizedDetail.contains("create reservation")) ->
            return "An active account sanction prevents reservations. Please contact your library."
        normalizedDetail.contains("only active members can create reservations") &&
            normalizedDetail.contains("sanction") ->
            return "An active account sanction prevents reservations. Please contact your library."
        normalizedDetail.contains("profile is sanctioned") ||
            normalizedDetail.contains("account is sanctioned") ||
            normalizedDetail.contains("sanctioned member") ||
            normalizedDetail.contains("active sanction") ->
            return "An active account sanction prevents this operation. Please contact your library."
        normalizedDetail.contains("reservation not found") ->
            return "The reservation could not be found."
        normalizedDetail.contains("book not found") ->
            return "This book is no longer available in the catalog."
        normalizedDetail.contains("loan not found") ->
            return "The loan could not be found."
        normalizedDetail.contains("only pending or ready reservations can be cancelled") ->
            return "This reservation has already been cancelled or can no longer be cancelled."
        normalizedDetail.contains("no copies available") ||
            normalizedDetail.contains("no available copies") ->
            return "No copies are currently available. You can join the waiting list."
        normalizedDetail.contains("only active members can create reservations") ->
            return "Your account is not eligible to place reservations. Please contact your library."
        normalizedDetail.contains("only members with an active profile can renew loans") ->
            return "Your account is not eligible to renew this loan. Please contact your library."
        normalizedDetail.contains("loan renewal limit reached") ->
            return "This loan has reached its renewal limit."
        normalizedDetail.contains("loans cannot be renewed while the book has active reservations") ->
            return "This book has active reservations, so the loan cannot be renewed."
        normalizedDetail.contains("only current, non-overdue loans can be renewed") ->
            return "Only current, non-overdue loans can be renewed."
        normalizedDetail.contains("this book currently has available copies") ->
            return "Copies are available now. Refresh the catalog before reserving."
    }

    if (action == message) return message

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

private fun String.containsAny(vararg values: String): Boolean =
    values.any { contains(it) }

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
