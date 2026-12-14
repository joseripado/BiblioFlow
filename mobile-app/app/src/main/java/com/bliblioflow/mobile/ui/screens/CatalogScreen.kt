package com.biblioflow.mobile.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.MenuBook
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NavHostController
import coil.compose.AsyncImage
import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.Category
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
fun CatalogScreen(
    viewModel: MemberViewModel,
    navController: NavHostController,
    onBookSelected: (Book) -> Unit
) {
    val catalogState by viewModel.catalogState.collectAsStateWithLifecycle()
    val searchQuery by viewModel.searchQuery.collectAsStateWithLifecycle()
    val availableOnly by viewModel.availableOnly.collectAsStateWithLifecycle()
    val selectedCategoryId by viewModel.selectedCategoryId.collectAsStateWithLifecycle()
    val categoriesState by viewModel.categoriesState.collectAsStateWithLifecycle()
    val reservationStatuses by viewModel.reservationStatuses.collectAsStateWithLifecycle()
    val inProgress by viewModel.reservationInProgress.collectAsStateWithLifecycle()
    val isCatalogPageLoading by viewModel.isCatalogPageLoading.collectAsStateWithLifecycle()
    val hasMoreCatalogPages by viewModel.hasMoreCatalogPages.collectAsStateWithLifecycle()
    val loansState by viewModel.loansState.collectAsStateWithLifecycle()
    val accountSanctioned = (loansState as? UiState.Success)
        ?.value
        ?.activeSanctions
        ?.isNotEmpty() == true
    val listState = rememberLazyListState()
    val loadedBooks = (catalogState as? UiState.Success)?.value.orEmpty()
    val visibleBooks by remember(loadedBooks, availableOnly) {
        derivedStateOf {
            if (availableOnly) loadedBooks.filter { it.availableCopies > 0 } else loadedBooks
        }
    }
    val shouldLoadMore by remember {
        derivedStateOf {
            val lastVisible = listState.layoutInfo.visibleItemsInfo.lastOrNull()?.index ?: 0
            listState.layoutInfo.totalItemsCount > 0 &&
                lastVisible >= listState.layoutInfo.totalItemsCount - 5
        }
    }

    LaunchedEffect(shouldLoadMore, catalogState, availableOnly) {
        if (shouldLoadMore && catalogState is UiState.Success && hasMoreCatalogPages) {
            viewModel.loadNextCatalogPage()
        }
    }

    Scaffold(
        topBar = {
            TopAppBar(
                title = {
                    Column {
                        Text("Explore", style = MaterialTheme.typography.titleLarge)
                        Text("Find something worth reading", style = MaterialTheme.typography.labelMedium)
                    }
                },
                actions = {
                    IconButton(onClick = viewModel::refresh) {
                        Icon(Icons.Default.Refresh, contentDescription = "Refresh catalogue")
                    }
                }
            )
        },
        bottomBar = {
            MemberBottomBar(MemberTab.EXPLORE) { navController.navigateToMemberTab(it) }
        }
    ) { padding ->
        PullToRefreshBox(
            isRefreshing = isCatalogPageLoading,
            onRefresh = viewModel::refresh,
            modifier = Modifier.padding(padding)
        ) {
            LazyColumn(
                state = listState,
                modifier = Modifier.fillMaxSize(),
                contentPadding = PaddingValues(
                    horizontal = AppSpacing.medium,
                    vertical = AppSpacing.medium
                ),
                verticalArrangement = Arrangement.spacedBy(AppSpacing.medium)
            ) {
                item(key = "catalog-intro") {
                    Text(
                        "A good book is closer than you think.",
                        style = MaterialTheme.typography.headlineSmall
                    )
                }

                item(key = "catalog-search") {
                    OutlinedTextField(
                        value = searchQuery,
                        onValueChange = viewModel::updateSearchQuery,
                        modifier = Modifier.fillMaxWidth(),
                        label = { Text("Search books or authors") },
                        singleLine = true,
                        leadingIcon = {
                            Icon(Icons.Default.Search, contentDescription = null)
                        },
                        trailingIcon = {
                            if (searchQuery.isNotEmpty()) {
                                IconButton(onClick = { viewModel.updateSearchQuery("") }) {
                                    Icon(Icons.Default.Close, contentDescription = "Clear search")
                                }
                            }
                        }
                    )
                }

                item(key = "catalog-filters") {
                    Column(verticalArrangement = Arrangement.spacedBy(AppSpacing.small)) {
                        when (val state = categoriesState) {
                            is UiState.Success -> LazyRow(
                                horizontalArrangement = Arrangement.spacedBy(AppSpacing.small)
                            ) {
                                item(key = "all-categories") {
                                    FilterChip(
                                        selected = selectedCategoryId == null,
                                        onClick = { viewModel.selectCategory(null) },
                                        label = { Text("All books") }
                                    )
                                }
                                items(state.value, key = Category::id) { category ->
                                    FilterChip(
                                        selected = selectedCategoryId == category.id,
                                        onClick = { viewModel.selectCategory(category.id) },
                                        label = { Text(category.name) }
                                    )
                                }
                            }
                            UiState.Loading -> Text(
                                "Loading categories…",
                                style = MaterialTheme.typography.bodySmall
                            )
                            UiState.Empty -> Unit
                            is UiState.Error -> Text(
                                "Categories are temporarily unavailable.",
                                color = MaterialTheme.colorScheme.error,
                                style = MaterialTheme.typography.bodySmall
                            )
                        }
                        FilterChip(
                            selected = availableOnly,
                            onClick = { viewModel.setAvailableOnly(!availableOnly) },
                            label = { Text("Available now") }
                        )
                    }
                }

                when (val state = catalogState) {
                    UiState.Loading -> {
                        if (loadedBooks.isEmpty()) {
                            item(key = "catalog-loading") {
                                CenteredMessage(
                                    "Finding books for you…",
                                    modifier = Modifier.fillMaxWidth().height(220.dp),
                                    isLoading = true
                                )
                            }
                        }
                    }
                    UiState.Empty -> item(key = "catalog-empty") {
                        EmptyCatalogMessage(searchQuery, availableOnly)
                    }
                    is UiState.Error -> item(key = "catalog-error") {
                        RetryMessage(
                            message = state.message,
                            onRetry = viewModel::refresh,
                            modifier = Modifier.fillMaxWidth()
                        )
                    }
                    is UiState.Success -> {
                        if (visibleBooks.isEmpty()) {
                            item(key = "catalog-filter-empty") {
                                Column(
                                    modifier = Modifier.fillMaxWidth().padding(AppSpacing.large),
                                    horizontalAlignment = Alignment.CenterHorizontally,
                                    verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
                                ) {
                                    Text(
                                        if (availableOnly) {
                                            "No available books in these results yet."
                                        } else {
                                            "No books match your search."
                                        },
                                        style = MaterialTheme.typography.titleMedium
                                    )
                                    if (availableOnly && hasMoreCatalogPages) {
                                        Text("There may be more on the next page.")
                                    } else {
                                        Text("Try a different title, author or category.")
                                    }
                                    if (hasMoreCatalogPages) {
                                        Button(
                                            onClick = viewModel::loadNextCatalogPage,
                                            enabled = !isCatalogPageLoading
                                        ) {
                                            Text("Load more")
                                        }
                                    }
                                }
                            }
                        }
                        items(visibleBooks, key = Book::id) { book ->
                            CatalogBookCard(
                                book = book,
                                reservationStatus = reservationStatuses[book.id],
                                isReserving = book.id in inProgress,
                                accountSanctioned = accountSanctioned,
                                onReserve = { viewModel.reserve(book) },
                                onDetails = { onBookSelected(book) }
                            )
                        }
                        if (isCatalogPageLoading && visibleBooks.isNotEmpty()) {
                            item(key = "catalog-next-page-loading") {
                                Box(
                                    modifier = Modifier.fillMaxWidth().padding(AppSpacing.medium),
                                    contentAlignment = Alignment.Center
                                ) {
                                    CircularProgressIndicator()
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun EmptyCatalogMessage(
    searchQuery: String,
    availableOnly: Boolean
) {
    Column(
        modifier = Modifier.fillMaxWidth().padding(AppSpacing.large),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(AppSpacing.small)
    ) {
        Text(
            if (availableOnly) "Nothing available in this selection" else "No books found",
            style = MaterialTheme.typography.titleLarge
        )
        Text(
            if (searchQuery.isNotBlank()) {
                "Try another title or author, or clear your search."
            } else {
                "Try another category or explore the full catalogue."
            },
            style = MaterialTheme.typography.bodyMedium
        )
    }
}

@Composable
private fun CatalogBookCard(
    book: Book,
    reservationStatus: ReservationStatus?,
    isReserving: Boolean,
    accountSanctioned: Boolean,
    onReserve: () -> Unit,
    onDetails: () -> Unit
) {
    Card(
        onClick = onDetails,
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface)
    ) {
        Row(
            modifier = Modifier.fillMaxWidth().padding(AppSpacing.medium),
            horizontalArrangement = Arrangement.spacedBy(AppSpacing.medium),
            verticalAlignment = Alignment.Top
        ) {
            BookCover(book)
            Column(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(AppSpacing.xSmall)
            ) {
                book.category?.let {
                    Text(
                        it.uppercase(),
                        color = MaterialTheme.colorScheme.secondary,
                        style = MaterialTheme.typography.labelSmall,
                        fontWeight = FontWeight.Bold
                    )
                }
                Text(
                    book.title,
                    style = MaterialTheme.typography.titleMedium,
                    maxLines = 2
                )
                Text(
                    book.authors,
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 2
                )
                Text(
                    availabilityLabel(book.availableCopies),
                    color = if (book.availableCopies > 0) {
                        MaterialTheme.colorScheme.secondary
                    } else {
                        MaterialTheme.colorScheme.onSurfaceVariant
                    },
                    style = MaterialTheme.typography.labelLarge
                )
                when (reservationStatus) {
                    ReservationStatus.PENDING -> Text(
                        "Waiting for availability",
                        style = MaterialTheme.typography.labelMedium
                    )
                    ReservationStatus.READY_FOR_PICKUP -> Text(
                        "Ready for pickup",
                        style = MaterialTheme.typography.labelMedium
                    )
                    else -> if (book.availableCopies == 0L) {
                        if (accountSanctioned) {
                            Text(
                                "Reservations are unavailable while an account notice is active.",
                                style = MaterialTheme.typography.labelMedium,
                                color = MaterialTheme.colorScheme.error
                            )
                        } else {
                            TextButton(
                                onClick = onReserve,
                                enabled = !isReserving,
                                contentPadding = PaddingValues(horizontal = 0.dp)
                            ) {
                                if (isReserving) {
                                    CircularProgressIndicator(
                                        modifier = Modifier.size(18.dp),
                                        strokeWidth = 2.dp
                                    )
                                    Spacer(Modifier.size(AppSpacing.small))
                                }
                                Text(if (isReserving) "Reserving…" else "Reserve")
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun BookCover(book: Book) {
    val imageUrl = book.coverImageUrl?.takeIf {
        it.startsWith("https://", ignoreCase = true)
    }
    var imageFailed by remember(imageUrl) { mutableStateOf(false) }
    Box(
        modifier = Modifier
            .size(width = 92.dp, height = 132.dp)
            .clip(RoundedCornerShape(12.dp)),
        contentAlignment = Alignment.Center
    ) {
        if (imageUrl != null && !imageFailed) {
            AsyncImage(
                model = imageUrl,
                contentDescription = "${book.title} cover",
                modifier = Modifier.fillMaxSize(),
                contentScale = ContentScale.Crop,
                onError = { imageFailed = true }
            )
        } else {
            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(AppSpacing.small),
                contentAlignment = Alignment.Center
            ) {
                androidx.compose.material3.Surface(
                    modifier = Modifier.fillMaxSize(),
                    shape = RoundedCornerShape(12.dp),
                    color = MaterialTheme.colorScheme.primaryContainer
                ) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(
                            Icons.AutoMirrored.Filled.MenuBook,
                            contentDescription = "Cover image unavailable",
                            tint = MaterialTheme.colorScheme.onPrimaryContainer,
                            modifier = Modifier.size(36.dp)
                        )
                    }
                }
            }
        }
    }
}

private fun availabilityLabel(count: Long): String = when {
    count <= 0 -> "Unavailable · reserve this title"
    count == 1L -> "Available · 1 copy"
    else -> "Available · $count copies"
}
