package com.biblioflow.mobile.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NavHostController
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.LoanStatus
import com.biblioflow.mobile.domain.model.Reservation
import com.biblioflow.mobile.domain.model.ReservationStatus
import com.biblioflow.mobile.domain.result.UiState
import com.biblioflow.mobile.presentation.member.MemberLoansData
import com.biblioflow.mobile.presentation.member.MemberViewModel
import com.biblioflow.mobile.ui.components.CenteredMessage
import com.biblioflow.mobile.ui.components.daysUntilDue
import com.biblioflow.mobile.ui.components.MemberBottomBar
import com.biblioflow.mobile.ui.components.MemberTab
import com.biblioflow.mobile.ui.components.RetryMessage
import com.biblioflow.mobile.ui.navigation.navigateToMemberTab
import com.biblioflow.mobile.ui.theme.AppSpacing
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MyLoansScreen(
    viewModel: MemberViewModel,
    navController: NavHostController
) {
    val loansState by viewModel.loansState.collectAsStateWithLifecycle()
    val isRefreshing by viewModel.isMemberDataRefreshing.collectAsStateWithLifecycle()
    val reservationActionsInProgress by viewModel.reservationActionsInProgress.collectAsStateWithLifecycle()
    val loanRenewalsInProgress by viewModel.loanRenewalsInProgress.collectAsStateWithLifecycle()
    var pendingCancellation by remember { mutableStateOf<Reservation?>(null) }

    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text("My library") },
                actions = {
                    IconButton(onClick = viewModel::refresh) {
                        Icon(Icons.Default.Refresh, contentDescription = "Refresh library activity")
                    }
                }
            )
        },
        bottomBar = {
            MemberBottomBar(MemberTab.LIBRARY) { navController.navigateToMemberTab(it) }
        }
    ) { padding ->
        PullToRefreshBox(
            isRefreshing = loansState is UiState.Loading || isRefreshing,
            onRefresh = viewModel::refresh,
            modifier = Modifier.padding(padding)
        ) {
            when (val state = loansState) {
                UiState.Loading -> CenteredMessage(
                    "Loading your library activity…",
                    isLoading = true
                )
                UiState.Empty -> CenteredMessage("Your library activity will appear here.")
                is UiState.Error -> RetryMessage(
                    message = state.message,
                    onRetry = viewModel::refresh,
                    modifier = Modifier.fillMaxSize()
                )
                is UiState.Success -> MyLibraryContent(
                    data = state.value,
                    reservationActionsInProgress = reservationActionsInProgress,
                    loanRenewalsInProgress = loanRenewalsInProgress,
                    onCancelReservation = { pendingCancellation = it },
                    onRenewLoan = viewModel::renewLoan
                )
            }
        }
    }

    pendingCancellation?.let { reservation ->
        AlertDialog(
            onDismissRequest = { pendingCancellation = null },
            title = { Text("Cancel this reservation?") },
            text = {
                val title = reservation.bookTitle.ifBlank { "this book" }
                Text(
                    "Cancel your request for $title? You can place a new request later if it’s still unavailable."
                )
            },
            confirmButton = {
                Button(
                    onClick = {
                        pendingCancellation = null
                        viewModel.cancelReservation(reservation)
                    }
                ) {
                    Text("Cancel reservation")
                }
            },
            dismissButton = {
                TextButton(onClick = { pendingCancellation = null }) {
                    Text("Keep it")
                }
            }
        )
    }
}

@Composable
private fun MyLibraryContent(
    data: MemberLoansData,
    reservationActionsInProgress: Set<String>,
    loanRenewalsInProgress: Set<String>,
    onCancelReservation: (Reservation) -> Unit,
    onRenewLoan: (Loan) -> Unit
) {
    var selectedSection by rememberSaveable { mutableIntStateOf(0) }
    val activeLoans = data.loans.filter { it.status != LoanStatus.RETURNED }

    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(
            horizontal = AppSpacing.medium,
            vertical = AppSpacing.medium
        ),
        verticalArrangement = Arrangement.spacedBy(AppSpacing.medium)
    ) {
        item(key = "library-intro") {
            Column(verticalArrangement = Arrangement.spacedBy(AppSpacing.xSmall)) {
                Text("Your reading life", style = MaterialTheme.typography.headlineSmall)
                Text(
                    "Keep track of returns, reservations and library updates.",
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }
        }

        item(key = "library-summary") {
            Card {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(AppSpacing.medium),
                    horizontalArrangement = Arrangement.SpaceEvenly
                ) {
                    SummaryMetric("On loan", data.dashboard.activeLoans)
                    SummaryMetric("Overdue", data.dashboard.overdueLoans)
                    SummaryMetric("Ready", data.dashboard.readyPickups)
                }
            }
        }

        if (data.activeSanctions.isNotEmpty()) {
            item(key = "sanction-alert") {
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
                            Text("Borrower: ${sanction.borrowerName}")
                            sanction.bookTitle?.let { Text("Book: $it") }
                            Text(sanction.reason)
                            Text(
                                "Active until ${formatDate(sanction.endDate)}",
                                style = MaterialTheme.typography.bodySmall
                            )
                        }
                        Text(
                            "Contact your library if you have questions about this notice.",
                            style = MaterialTheme.typography.bodySmall
                        )
                    }
                }
            }
        }

        if (activeLoans.any { it.bookTitle.isBlank() }) {
            item(key = "loan-title-availability-note") {
                Text(
                    "Book titles aren’t available for every loan here. Your library can help identify any item.",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }
        }

        item(key = "library-tabs") {
            TabRow(selectedTabIndex = selectedSection) {
                listOf("Loans", "Reservations").forEachIndexed { index, label ->
                    Tab(
                        selected = selectedSection == index,
                        onClick = { selectedSection = index },
                        text = { Text(label) }
                    )
                }
            }
        }

        if (selectedSection == 0) {
            if (activeLoans.isEmpty()) {
                item(key = "loans-empty") {
                    EmptyLibrarySection(
                        title = "No current loans",
                        body = "Books you borrow and their return dates will appear here."
                    )
                }
            } else {
                items(activeLoans, key = Loan::id) { loan ->
                    LoanCard(
                        loan = loan,
                        isRenewing = loan.id in loanRenewalsInProgress,
                        renewalsLimitReached = loan.renewalsCount >= 2,
                        accountSanctioned = data.activeSanctions.isNotEmpty(),
                        onRenew = { onRenewLoan(loan) }
                    )
                }
            }
            val returnedLoans = data.loans.filter { it.status == LoanStatus.RETURNED }
            if (returnedLoans.isNotEmpty()) {
                item(key = "returned-heading") {
                    Text("Returned", style = MaterialTheme.typography.titleMedium)
                }
                items(returnedLoans, key = Loan::id) { loan ->
                    ReturnedLoanCard(loan)
                }
            }
        } else if (data.reservations.isEmpty()) {
            item(key = "reservations-empty") {
                EmptyLibrarySection(
                    title = "No reservations",
                    body = "When you request an unavailable book, you’ll see its progress here."
                )
            }
        } else {
            items(data.reservations, key = Reservation::id) { reservation ->
                ReservationCard(
                    reservation = reservation,
                    isCancelling = reservation.id in reservationActionsInProgress,
                    canCancel = reservation.status == ReservationStatus.PENDING ||
                        reservation.status == ReservationStatus.READY_FOR_PICKUP,
                    onCancel = { onCancelReservation(reservation) }
                )
            }
        }
    }
}

@Composable
private fun SummaryMetric(label: String, value: Int) {
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        Text(value.toString(), style = MaterialTheme.typography.headlineSmall)
        Text(label, style = MaterialTheme.typography.labelMedium)
    }
}

@Composable
private fun EmptyLibrarySection(title: String, body: String) {
    Card {
        Column(
            modifier = Modifier.fillMaxWidth().padding(AppSpacing.large),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
        ) {
            Text(title, style = MaterialTheme.typography.titleLarge)
            Text(body, style = MaterialTheme.typography.bodyMedium)
        }
    }
}

@Composable
private fun LoanCard(
    loan: Loan,
    isRenewing: Boolean,
    renewalsLimitReached: Boolean,
    accountSanctioned: Boolean,
    onRenew: () -> Unit
) {
    val overdue = loan.status == LoanStatus.OVERDUE || loan.isPastDue()
    Card {
        Column(
            modifier = Modifier.fillMaxWidth().padding(AppSpacing.medium),
            verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
        ) {
            Text(
                loan.bookTitle.ifBlank { "Book details unavailable" },
                style = MaterialTheme.typography.titleMedium,
                fontWeight = FontWeight.SemiBold
            )
            loan.bookAuthors.takeIf(String::isNotBlank)?.let { Text(it) }
            Text(
                when {
                    overdue -> "Overdue · return as soon as you can"
                    loan.daysUntilDue() == 0L -> "Due today"
                    loan.daysUntilDue() == 1L -> "Due tomorrow"
                    loan.daysUntilDue() != null -> "Due in ${loan.daysUntilDue()} days"
                    else -> "Due ${formatDate(loan.dueDate)}"
                },
                color = if (overdue) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.onSurface,
                style = MaterialTheme.typography.labelLarge
            )
            Text(
                "Borrowed ${formatDate(loan.loanDate)}",
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant
            )
            if (loan.status == LoanStatus.ACTIVE && !overdue) {
                val canRenew =
                    !isRenewing && !renewalsLimitReached && !accountSanctioned
                Button(onClick = onRenew, enabled = canRenew) {
                    if (isRenewing) {
                        CircularProgressIndicator(modifier = Modifier.size(18.dp), strokeWidth = 2.dp)
                    } else {
                        Text("Renew loan")
                    }
                }
                if (renewalsLimitReached) {
                    Text(
                        "Renewal limit reached.",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant
                    )
                } else if (accountSanctioned) {
                    Text(
                        "Renewals are unavailable while an account notice is active.",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.error
                    )
                }
            } else if (overdue) {
                Text(
                    "Renewal may not be available for overdue items. Please ask your library.",
                    style = MaterialTheme.typography.bodySmall
                )
            }
        }
    }
}

@Composable
private fun ReturnedLoanCard(loan: Loan) {
    Card {
        Column(
            modifier = Modifier.fillMaxWidth().padding(AppSpacing.medium),
            verticalArrangement = Arrangement.spacedBy(AppSpacing.xSmall)
        ) {
            Text(
                loan.bookTitle.ifBlank { "Returned book" },
                style = MaterialTheme.typography.titleMedium
            )
            Text(
                loan.returnDate?.let { "Returned ${formatDate(it)}" } ?: "Returned",
                style = MaterialTheme.typography.bodyMedium
            )
        }
    }
}

@Composable
private fun ReservationCard(
    reservation: Reservation,
    isCancelling: Boolean,
    canCancel: Boolean,
    onCancel: () -> Unit
) {
    val isReady = reservation.status == ReservationStatus.READY_FOR_PICKUP
    Card(
        colors = CardDefaults.cardColors(
            containerColor = if (isReady) {
                MaterialTheme.colorScheme.secondaryContainer
            } else {
                MaterialTheme.colorScheme.surface
            }
        )
    ) {
        Column(
            modifier = Modifier.fillMaxWidth().padding(AppSpacing.medium),
            verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
        ) {
            Text(
                reservation.bookTitle.ifBlank { "Reserved book" },
                style = MaterialTheme.typography.titleMedium,
                fontWeight = FontWeight.SemiBold
            )
            reservation.borrowerName.takeIf(String::isNotBlank)?.let {
                Text("Borrower: $it", style = MaterialTheme.typography.bodySmall)
            }
            Text(
                when (reservation.status) {
                    ReservationStatus.READY_FOR_PICKUP -> "Ready for pickup"
                    ReservationStatus.PENDING -> "Waiting for availability"
                    ReservationStatus.COMPLETED -> "Collected"
                    ReservationStatus.EXPIRED -> "Pickup window ended"
                    ReservationStatus.CANCELLED -> "Cancelled"
                },
                style = MaterialTheme.typography.bodyLarge
            )
            when (reservation.status) {
                ReservationStatus.READY_FOR_PICKUP -> {
                    reservation.pickupDeadline?.let {
                        Text("Please collect by ${formatDate(it)}.")
                    }
                    Text("Visit your library to collect this book.")
                }
                ReservationStatus.PENDING ->
                    Text("Requested ${formatDate(reservation.requestedAt)}.")
                else -> Unit
            }
            if (canCancel) {
                OutlinedButton(onClick = onCancel, enabled = !isCancelling) {
                    if (isCancelling) {
                        CircularProgressIndicator(
                            modifier = Modifier.size(18.dp),
                            strokeWidth = 2.dp
                        )
                    } else {
                        Text("Cancel reservation")
                    }
                }
            }
        }
    }
}

private fun Loan.isPastDue(): Boolean = try {
    status != LoanStatus.RETURNED && Instant.parse(dueDate).isBefore(Instant.now())
} catch (_: Exception) {
    false
}

private fun formatDate(value: String): String = try {
    Instant.parse(value)
        .atZone(ZoneId.systemDefault())
        .format(DateTimeFormatter.ofPattern("MMM d, yyyy"))
} catch (_: Exception) {
    "date unavailable"
}
