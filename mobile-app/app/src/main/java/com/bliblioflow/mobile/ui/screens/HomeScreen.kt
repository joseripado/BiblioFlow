package com.biblioflow.mobile.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NavHostController
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.LoanStatus
import com.biblioflow.mobile.domain.model.ReservationStatus
import com.biblioflow.mobile.domain.result.UiState
import com.biblioflow.mobile.presentation.member.MemberLoansData
import com.biblioflow.mobile.presentation.member.MemberViewModel
import com.biblioflow.mobile.ui.components.CenteredMessage
import com.biblioflow.mobile.ui.components.MemberBottomBar
import com.biblioflow.mobile.ui.components.MemberTab
import com.biblioflow.mobile.ui.components.RetryMessage
import com.biblioflow.mobile.ui.navigation.CatalogRoute
import com.biblioflow.mobile.ui.navigation.LoansRoute
import com.biblioflow.mobile.ui.navigation.ProfileRoute
import com.biblioflow.mobile.ui.theme.AppSpacing
import java.time.Duration
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun HomeScreen(
    viewModel: MemberViewModel,
    navController: NavHostController
) {
    val loansState by viewModel.loansState.collectAsStateWithLifecycle()
    val isRefreshing by viewModel.isMemberDataRefreshing.collectAsStateWithLifecycle()

    Scaffold(
        topBar = {
            TopAppBar(
                title = {
                    Column {
                        Text("BiblioFlow", style = MaterialTheme.typography.titleLarge)
                        Text("Your library, made simple", style = MaterialTheme.typography.labelMedium)
                    }
                },
                actions = {
                    IconButton(onClick = viewModel::refresh) {
                        Icon(Icons.Default.Refresh, contentDescription = "Refresh library activity")
                    }
                }
            )
        },
        bottomBar = {
            MemberBottomBar(MemberTab.HOME) { tab ->
                when (tab) {
                    MemberTab.HOME -> Unit
                    MemberTab.EXPLORE -> navController.navigate(CatalogRoute)
                    MemberTab.LIBRARY -> navController.navigate(LoansRoute)
                    MemberTab.PROFILE -> navController.navigate(ProfileRoute)
                }
            }
        }
    ) { padding ->
        PullToRefreshBox(
            isRefreshing = loansState is UiState.Loading || isRefreshing,
            onRefresh = viewModel::refresh,
            modifier = Modifier.padding(padding)
        ) {
            when (val state = loansState) {
                UiState.Loading -> CenteredMessage(
                    "Getting your library ready…",
                    isLoading = true
                )
                UiState.Empty -> HomeEmptyState(
                    modifier = Modifier.fillMaxSize(),
                    onExplore = { navController.navigate(CatalogRoute) }
                )
                is UiState.Error -> RetryMessage(
                    message = state.message,
                    onRetry = viewModel::refresh,
                    modifier = Modifier.fillMaxSize()
                )
                is UiState.Success -> HomeContent(
                    data = state.value,
                    onExplore = { navController.navigate(CatalogRoute) },
                    onLibrary = { navController.navigate(LoansRoute) }
                )
            }
        }
    }
}

@Composable
private fun HomeContent(
    data: MemberLoansData,
    onExplore: () -> Unit,
    onLibrary: () -> Unit
) {
    val firstName = data.profile.fullName.trim().substringBefore(' ').ifBlank { "there" }
    val urgentLoans = data.loans
        .filter { it.status == LoanStatus.ACTIVE || it.status == LoanStatus.OVERDUE }
        .sortedBy { it.dueDate }
        .filter { loan -> loan.daysUntilDue()?.let { it <= 3 } == true }
    val readyReservations = data.reservations.filter {
        it.status == ReservationStatus.READY_FOR_PICKUP
    }

    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(
            horizontal = AppSpacing.medium,
            vertical = AppSpacing.large
        ),
        verticalArrangement = Arrangement.spacedBy(AppSpacing.medium)
    ) {
        item(key = "home-greeting") {
            Column(verticalArrangement = Arrangement.spacedBy(AppSpacing.small)) {
                Text(
                    "Hello, $firstName",
                    style = MaterialTheme.typography.headlineMedium
                )
                Text(
                    "Here’s what’s happening with your library.",
                    style = MaterialTheme.typography.bodyLarge,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }
        }

        if (readyReservations.isNotEmpty()) {
            item(key = "pickup-alert") {
                Card(
                    colors = CardDefaults.cardColors(
                        containerColor = MaterialTheme.colorScheme.secondaryContainer
                    )
                ) {
                    Column(
                        modifier = Modifier.padding(AppSpacing.medium),
                        verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
                    ) {
                        Text(
                            "Ready for pickup",
                            style = MaterialTheme.typography.titleMedium
                        )
                        Text(
                            if (readyReservations.size == 1) {
                                "A reservation is ready at your library."
                            } else {
                                "${readyReservations.size} reservations are ready at your library."
                            }
                        )
                        OutlinedButton(onClick = onLibrary) {
                            Text("View reservations")
                        }
                    }
                }
            }
        }

        if (urgentLoans.isNotEmpty()) {
            item(key = "due-soon-alert") {
                Card(
                    colors = CardDefaults.cardColors(
                        containerColor = MaterialTheme.colorScheme.errorContainer
                    )
                ) {
                    Column(
                        modifier = Modifier.padding(AppSpacing.medium),
                        verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
                    ) {
                        Text(
                            if (urgentLoans.size == 1) {
                                "A book needs your attention"
                            } else {
                                "Books need your attention"
                            },
                            style = MaterialTheme.typography.titleMedium
                        )
                        urgentLoans.take(2).forEach { loan ->
                            Text(loan.dueSummary())
                        }
                        OutlinedButton(onClick = onLibrary) {
                            Text("View my loans")
                        }
                    }
                }
            }
        }

        if (data.activeSanctions.isNotEmpty()) {
            item(key = "account-notice") {
                Card(
                    colors = CardDefaults.cardColors(
                        containerColor = MaterialTheme.colorScheme.errorContainer
                    )
                ) {
                    Column(
                        modifier = Modifier.padding(AppSpacing.medium),
                        verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
                    ) {
                        Text("Account notice", style = MaterialTheme.typography.titleMedium)
                        data.activeSanctions.forEach { sanction ->
                            Text(sanction.reason)
                            Text(
                                "Active until ${formatShortDate(sanction.endDate)}",
                                style = MaterialTheme.typography.bodySmall
                            )
                        }
                        Text(
                            "Contact your library if you have questions.",
                            style = MaterialTheme.typography.bodySmall
                        )
                    }
                }
            }
        }

        item(key = "account-overview-heading") {
            Text("Your overview", style = MaterialTheme.typography.titleLarge)
        }
        item(key = "account-overview") {
            Card {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(AppSpacing.medium),
                    horizontalArrangement = Arrangement.SpaceEvenly
                ) {
                    OverviewMetric("On loan", data.dashboard.activeLoans)
                    OverviewMetric("Overdue", data.dashboard.overdueLoans)
                    OverviewMetric("Pickups", data.dashboard.readyPickups)
                }
            }
        }

        item(key = "recent-activity-heading") {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween
            ) {
                Text("Coming up", style = MaterialTheme.typography.titleLarge)
                androidx.compose.material3.TextButton(onClick = onLibrary) {
                    Text("See all")
                }
            }
        }
        if (urgentLoans.isEmpty() && readyReservations.isEmpty()) {
            item(key = "all-caught-up") {
                Card {
                    Column(
                        modifier = Modifier.padding(AppSpacing.medium),
                        verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
                    ) {
                        Text(
                            "You’re all caught up",
                            style = MaterialTheme.typography.titleMedium
                        )
                        Text("We’ll show your loans and pickup reminders here.")
                    }
                }
            }
        } else {
            items(urgentLoans.take(2), key = Loan::id) { loan ->
                ComingUpLoanCard(loan)
            }
        }

        item(key = "discover-heading") {
            Column(verticalArrangement = Arrangement.spacedBy(AppSpacing.small)) {
                Text("Find your next read", style = MaterialTheme.typography.titleLarge)
                Text(
                    "Explore the catalogue and check availability before you visit.",
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
                Button(onClick = onExplore) {
                    Text("Explore books")
                }
            }
        }
    }
}

@Composable
private fun OverviewMetric(label: String, value: Int) {
    Column(horizontalAlignment = androidx.compose.ui.Alignment.CenterHorizontally) {
        Text(value.toString(), style = MaterialTheme.typography.headlineSmall)
        Text(label, style = MaterialTheme.typography.labelMedium)
    }
}

@Composable
private fun ComingUpLoanCard(loan: Loan) {
    Card {
        Column(
            modifier = Modifier.padding(AppSpacing.medium),
            verticalArrangement = Arrangement.spacedBy(AppSpacing.xSmall)
        ) {
            Text(
                loan.bookTitle.ifBlank { "Your loan" },
                style = MaterialTheme.typography.titleMedium,
                fontWeight = FontWeight.SemiBold
            )
            Text(loan.dueSummary(), style = MaterialTheme.typography.bodyMedium)
        }
    }
}

@Composable
private fun HomeEmptyState(
    modifier: Modifier,
    onExplore: () -> Unit
) {
    Column(
        modifier = modifier.padding(AppSpacing.large),
        verticalArrangement = Arrangement.Center,
        horizontalAlignment = androidx.compose.ui.Alignment.CenterHorizontally
    ) {
        Text("Welcome to your library", style = MaterialTheme.typography.headlineSmall)
        Text(
            "Find a book to get started. Your loans and reservations will appear here.",
            modifier = Modifier.padding(vertical = AppSpacing.medium),
            style = MaterialTheme.typography.bodyLarge
        )
        Button(onClick = onExplore) { Text("Explore books") }
    }
}

private fun Loan.daysUntilDue(): Long? = try {
    Duration.between(Instant.now(), Instant.parse(dueDate)).toDays()
} catch (_: Exception) {
    null
}

private fun Loan.dueSummary(): String {
    val days = daysUntilDue()
    val date = try {
        Instant.parse(dueDate)
            .atZone(ZoneId.systemDefault())
            .format(DateTimeFormatter.ofPattern("MMM d"))
    } catch (_: Exception) {
        "your return date"
    }

    return when {
        status == LoanStatus.OVERDUE || days?.let { it < 0 } == true ->
            "Overdue · please return by $date"
        days == 0L -> "Due today · return by the end of the day"
        days == 1L -> "Due tomorrow · $date"
        days != null -> "Due in $days days · $date"
        else -> "Due $date"
    }
}

private fun formatShortDate(value: String): String = try {
    Instant.parse(value)
        .atZone(ZoneId.systemDefault())
        .format(DateTimeFormatter.ofPattern("MMM d"))
} catch (_: Exception) {
    "date unavailable"
}
