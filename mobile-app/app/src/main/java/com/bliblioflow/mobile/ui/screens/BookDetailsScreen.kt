package com.biblioflow.mobile.ui.screens

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.MenuBook
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NavHostController
import coil.compose.AsyncImage
import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.ReservationStatus
import com.biblioflow.mobile.domain.result.UiState
import com.biblioflow.mobile.presentation.member.MemberViewModel
import com.biblioflow.mobile.ui.components.CenteredMessage
import com.biblioflow.mobile.ui.components.MemberBottomBar
import com.biblioflow.mobile.ui.components.MemberTab
import com.biblioflow.mobile.ui.components.RetryMessage
import com.biblioflow.mobile.ui.navigation.navigateToMemberTab
import com.biblioflow.mobile.ui.theme.AppSpacing

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun BookDetailsScreen(
    bookId: String,
    viewModel: MemberViewModel,
    navController: NavHostController,
    onBack: () -> Unit
) {
    val bookDetailsState by viewModel.bookDetailsState.collectAsStateWithLifecycle()
    val reservationStatuses by viewModel.reservationStatuses.collectAsStateWithLifecycle()
    val reservationInProgress by viewModel.reservationInProgress.collectAsStateWithLifecycle()
    val loansState by viewModel.loansState.collectAsStateWithLifecycle()
    val accountSanctioned = (loansState as? UiState.Success)
        ?.value
        ?.activeSanctions
        ?.isNotEmpty() == true

    LaunchedEffect(bookId, viewModel) {
        viewModel.loadBookDetails(bookId)
    }

    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text("Book details") },
                navigationIcon = {
                    IconButton(onClick = onBack) {
                        Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Back")
                    }
                },
                actions = {
                    IconButton(onClick = { viewModel.refreshBookDetails(bookId) }) {
                        Icon(Icons.Default.Refresh, contentDescription = "Refresh book availability")
                    }
                }
            )
        },
        bottomBar = {
            MemberBottomBar(MemberTab.EXPLORE) { navController.navigateToMemberTab(it) }
        }
    ) { padding ->
        val contentModifier = Modifier
            .fillMaxSize()
            .padding(padding)
        when (val state = bookDetailsState) {
            UiState.Loading -> CenteredMessage(
                "Loading book details…",
                modifier = contentModifier,
                isLoading = true
            )
            UiState.Empty -> Box(contentModifier, contentAlignment = Alignment.Center) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text(
                        "This book is no longer available in the catalog.",
                        style = MaterialTheme.typography.bodyLarge
                    )
                    Button(onClick = onBack) { Text("Back to catalog") }
                }
            }
            is UiState.Error -> RetryMessage(
                message = state.message,
                onRetry = { viewModel.loadBookDetails(bookId) },
                modifier = contentModifier
            )
            is UiState.Success -> BookDetailsContent(
                book = state.value,
                viewModel = viewModel,
                navController = navController,
                reservationStatus = reservationStatuses[bookId],
                reservationInProgress = reservationInProgress,
                accountSanctioned = accountSanctioned,
                modifier = contentModifier
            )
        }
    }
}

@Composable
private fun BookDetailsContent(
    book: Book,
    viewModel: MemberViewModel,
    navController: NavHostController,
    reservationStatus: ReservationStatus?,
    reservationInProgress: Set<String>,
    accountSanctioned: Boolean,
    modifier: Modifier
) {
    val isReserving = book.id in reservationInProgress

    Column(
        modifier = modifier
            .verticalScroll(rememberScrollState())
            .padding(horizontal = AppSpacing.medium, vertical = AppSpacing.large),
        verticalArrangement = Arrangement.spacedBy(AppSpacing.medium)
    ) {
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .height(300.dp)
                    .background(
                        MaterialTheme.colorScheme.primaryContainer,
                        MaterialTheme.shapes.large
                    ),
                contentAlignment = Alignment.Center
            ) {
                val imageUrl = book.coverImageUrl?.takeIf {
                    it.startsWith("https://", ignoreCase = true)
                }
                var imageFailed by remember(imageUrl) { mutableStateOf(false) }
                if (imageUrl != null && !imageFailed) {
                    AsyncImage(
                        model = imageUrl,
                        contentDescription = "${book.title} cover",
                        modifier = Modifier.fillMaxSize(),
                        contentScale = ContentScale.Fit,
                        onError = { imageFailed = true }
                    )
                } else {
                    Icon(
                        Icons.AutoMirrored.Filled.MenuBook,
                        contentDescription = null,
                        tint = MaterialTheme.colorScheme.onPrimaryContainer,
                        modifier = Modifier.size(72.dp)
                    )
                }
            }

            Column(verticalArrangement = Arrangement.spacedBy(AppSpacing.xSmall)) {
                Text(book.title, style = MaterialTheme.typography.headlineMedium)
                Text(
                    book.authors,
                    style = MaterialTheme.typography.titleMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }

            Card {
                Column(
                    modifier = Modifier.padding(AppSpacing.medium),
                    verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
                ) {
                    Text(
                        if (book.availableCopies > 0) {
                            if (book.availableCopies == 1L) "Available now · 1 copy" else
                                "Available now · ${book.availableCopies} copies"
                        } else {
                            "Currently unavailable"
                        },
                        style = MaterialTheme.typography.titleMedium,
                        color = if (book.availableCopies > 0) {
                            MaterialTheme.colorScheme.secondary
                        } else {
                            MaterialTheme.colorScheme.onSurface
                        }
                    )
                    Text(
                        when (reservationStatus) {
                            ReservationStatus.PENDING ->
                                "Your request is waiting for an available copy."
                            ReservationStatus.READY_FOR_PICKUP ->
                                "Your reservation is ready. Visit your library to collect it."
                            else -> if (book.availableCopies > 0) {
                                "You can borrow this book from your library."
                            } else {
                                "You can reserve it and your library will update the request status."
                            }
                        },
                        style = MaterialTheme.typography.bodyMedium
                    )
                    if (reservationStatus == null && book.availableCopies == 0L) {
                        if (accountSanctioned) {
                            Text(
                                "Reservations are unavailable while an account notice is active.",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.error
                            )
                        } else {
                            Button(
                                onClick = { viewModel.reserve(book) },
                                enabled = !isReserving,
                                modifier = Modifier.fillMaxWidth()
                            ) {
                                if (isReserving) {
                                    CircularProgressIndicator(
                                        modifier = Modifier.size(18.dp),
                                        strokeWidth = 2.dp
                                    )
                                    Spacer(Modifier.size(AppSpacing.small))
                                }
                                Text(if (isReserving) "Reserving…" else "Reserve this book")
                            }
                        }
                    }
                }
            }

            Text("About this book", style = MaterialTheme.typography.titleLarge)
            book.description?.takeIf(String::isNotBlank)?.let {
                Text(it, style = MaterialTheme.typography.bodyLarge)
            } ?: Text(
                "A description hasn’t been added yet.",
                style = MaterialTheme.typography.bodyLarge,
                color = MaterialTheme.colorScheme.onSurfaceVariant
            )

            Card {
                Column(
                    modifier = Modifier.padding(AppSpacing.medium),
                    verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
                ) {
                    DetailRow("Category", book.category ?: "Not specified")
                    book.publisher?.let { DetailRow("Publisher", it) }
                    book.publicationYear?.let { DetailRow("Published", it.toString()) }
                    DetailRow("ISBN", book.isbn)
                    DetailRow("Language", book.language)
                }
            }
        }
    }

@Composable
private fun DetailRow(label: String, value: String) {
    Column(verticalArrangement = Arrangement.spacedBy(AppSpacing.xSmall)) {
        Text(label, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(value, fontWeight = FontWeight.Medium)
    }
}
