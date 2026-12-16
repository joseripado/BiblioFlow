package com.biblioflow.mobile.presentation.member

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.biblioflow.mobile.domain.model.Book
import com.biblioflow.mobile.domain.model.Category
import com.biblioflow.mobile.domain.model.Dashboard
import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.Profile
import com.biblioflow.mobile.domain.model.Reservation
import com.biblioflow.mobile.domain.model.ReservationStatus
import com.biblioflow.mobile.domain.model.Sanction
import com.biblioflow.mobile.domain.repository.LibraryRepository
import com.biblioflow.mobile.domain.result.OperationResult
import com.biblioflow.mobile.domain.result.UiState
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.FlowPreview
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.debounce
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

data class MemberLoansData(
    val profile: Profile,
    val dashboard: Dashboard,
    val loans: List<Loan>,
    val reservations: List<Reservation>,
    val activeSanctions: List<Sanction>
)

private data class MemberRepositoryResults(
    val profile: OperationResult<Profile>,
    val dashboard: OperationResult<Dashboard>,
    val loans: OperationResult<List<Loan>>,
    val reservations: OperationResult<List<Reservation>>,
    val sanctions: OperationResult<List<Sanction>>
)

@OptIn(FlowPreview::class)
class MemberViewModel(
    private val libraryRepository: LibraryRepository
) : ViewModel() {
    private val _searchQuery = MutableStateFlow("")
    val searchQuery = _searchQuery.asStateFlow()

    private val _availableOnly = MutableStateFlow(false)
    val availableOnly = _availableOnly.asStateFlow()

    private val _selectedCategoryId = MutableStateFlow<String?>(null)
    val selectedCategoryId = _selectedCategoryId.asStateFlow()

    private val _categoriesState = MutableStateFlow<UiState<List<Category>>>(UiState.Loading)
    val categoriesState = _categoriesState.asStateFlow()

    private val _catalogState = MutableStateFlow<UiState<List<Book>>>(UiState.Loading)
    val catalogState = _catalogState.asStateFlow()

    private val _bookDetailsState = MutableStateFlow<UiState<Book>>(UiState.Loading)
    val bookDetailsState = _bookDetailsState.asStateFlow()

    private val _isCatalogPageLoading = MutableStateFlow(false)
    val isCatalogPageLoading = _isCatalogPageLoading.asStateFlow()

    private val _hasMoreCatalogPages = MutableStateFlow(true)
    val hasMoreCatalogPages = _hasMoreCatalogPages.asStateFlow()

    private val _loansState = MutableStateFlow<UiState<MemberLoansData>>(UiState.Loading)
    val loansState = _loansState.asStateFlow()

    private val _isMemberDataRefreshing = MutableStateFlow(false)
    val isMemberDataRefreshing = _isMemberDataRefreshing.asStateFlow()

    private val _profileUpdateState = MutableStateFlow<UiState<Profile>>(UiState.Empty)
    val profileUpdateState = _profileUpdateState.asStateFlow()

    private val _reservationStatuses = MutableStateFlow<Map<String, ReservationStatus>>(emptyMap())
    val reservationStatuses = _reservationStatuses.asStateFlow()

    private val _reservationInProgress = MutableStateFlow<Set<String>>(emptySet())
    val reservationInProgress = _reservationInProgress.asStateFlow()

    private val _reservationActionsInProgress = MutableStateFlow<Set<String>>(emptySet())
    val reservationActionsInProgress = _reservationActionsInProgress.asStateFlow()

    private val _loanRenewalsInProgress = MutableStateFlow<Set<String>>(emptySet())
    val loanRenewalsInProgress = _loanRenewalsInProgress.asStateFlow()

    private val _events = MutableSharedFlow<String>(extraBufferCapacity = 1)
    val events = _events.asSharedFlow()

    private var currentPage = 0
    private var isLoadingPage = false
    private var hasMorePages = true
    private var catalogGeneration = 0
    private var memberGeneration = 0L
    private var memberDataRequestId = 0L
    private var bookDetailsRequestId = 0L
    private var memberDataJob: Job? = null
    private var memberDataReloadRequested = false
    private var categoriesJob: Job? = null
    private var catalogLoadJob: Job? = null
    private val pageSize = 30

    private var started = false

    fun start() {
        if (started) return
        started = true
        viewModelScope.launch {
            kotlinx.coroutines.flow.combine(_searchQuery, _selectedCategoryId) { query, category ->
                query to category
            }
                .debounce(300)
                .distinctUntilChanged()
                .collectLatest { loadCatalog(reset = true) }
        }
    }

    fun updateSearchQuery(query: String) {
        _searchQuery.value = query
    }

    fun setAvailableOnly(enabled: Boolean) {
        _availableOnly.value = enabled
    }

    fun selectCategory(categoryId: String?) {
        _selectedCategoryId.value = categoryId
    }

    fun loadCategories() {
        if (categoriesJob?.isActive == true) return
        categoriesJob = viewModelScope.launch {
            _categoriesState.value = UiState.Loading
            when (val result = libraryRepository.fetchCategories()) {
                is OperationResult.Success -> {
                    _categoriesState.value = result.value
                        .takeIf(List<Category>::isNotEmpty)
                        ?.let(UiState<List<Category>>::Success)
                        ?: UiState.Empty
                }
                is OperationResult.Failure -> {
                    _categoriesState.value = UiState.Error(result.message)
                }
            }
        }
    }

    fun refresh() {
        loadCatalog(reset = true, keepPrevious = true)
        loadCategories()
        loadMemberData()
    }

    fun loadBookDetails(bookId: String) {
        val requestId = ++bookDetailsRequestId
        _bookDetailsState.value = UiState.Loading
        viewModelScope.launch {
            when (val result = libraryRepository.fetchBook(bookId)) {
                is OperationResult.Success -> {
                    if (requestId == bookDetailsRequestId) {
                        _bookDetailsState.value = result.value
                            ?.let(UiState<Book>::Success)
                            ?: UiState.Empty
                    }
                }
                is OperationResult.Failure -> {
                    if (requestId == bookDetailsRequestId) {
                        _bookDetailsState.value = UiState.Error(result.message)
                    }
                }
            }
        }
    }

    fun refreshBookDetails(bookId: String) {
        refresh()
        loadBookDetails(bookId)
    }

    fun loadNextCatalogPage() {
        if (!isLoadingPage && hasMorePages) {
            viewModelScope.launch { loadCatalog(reset = false) }
        }
    }

    fun loadMemberData() {
        if (memberDataJob?.isActive == true) {
            memberDataReloadRequested = true
            _isMemberDataRefreshing.value = _loansState.value is UiState.Success
            return
        }

        val memberGenerationAtRequest = memberGeneration
        val requestId = ++memberDataRequestId
        _isMemberDataRefreshing.value = _loansState.value is UiState.Success
        memberDataJob = viewModelScope.launch {
            try {
                loadLoansAndReservations(memberGenerationAtRequest, requestId)
            } finally {
                if (requestId == memberDataRequestId) {
                    memberDataJob = null
                    if (
                        memberDataReloadRequested &&
                        memberGenerationAtRequest == memberGeneration &&
                        viewModelScope.coroutineContext[Job]?.isActive == true
                    ) {
                        memberDataReloadRequested = false
                        loadMemberData()
                    } else {
                        memberDataReloadRequested = false
                        _isMemberDataRefreshing.value = false
                    }
                }
            }
        }
    }

    fun updateProfileName(fullName: String) {
        if (_profileUpdateState.value is UiState.Loading) return
        val normalizedName = fullName.trim()
        if (normalizedName.isEmpty()) {
            val message = "Full name cannot be blank."
            _profileUpdateState.value = UiState.Error(message)
            return
        }

        _profileUpdateState.value = UiState.Loading
        viewModelScope.launch {
            when (val result = libraryRepository.updateProfileName(normalizedName)) {
                is OperationResult.Success -> {
                    val current = _loansState.value
                    if (current is UiState.Success) {
                        _loansState.value = UiState.Success(
                            current.value.copy(profile = result.value)
                        )
                    }
                    _profileUpdateState.value = UiState.Success(result.value)
                    _events.emit("Profile updated.")
                    loadMemberData()
                }
                is OperationResult.Failure -> {
                    _profileUpdateState.value = UiState.Error(result.message)
                }
            }
        }
    }

    fun clearProfileUpdateState() {
        if (_profileUpdateState.value !is UiState.Loading) {
            _profileUpdateState.value = UiState.Empty
        }
    }

    fun clearMemberData() {
        memberGeneration += 1
        memberDataRequestId += 1
        bookDetailsRequestId += 1
        memberDataReloadRequested = false
        memberDataJob?.cancel()
        memberDataJob = null
        _isMemberDataRefreshing.value = false
        _loansState.value = UiState.Empty
        _bookDetailsState.value = UiState.Empty
        _profileUpdateState.value = UiState.Empty
        _reservationStatuses.value = emptyMap()
        _reservationInProgress.value = emptySet()
        _reservationActionsInProgress.value = emptySet()
        _loanRenewalsInProgress.value = emptySet()
    }

    fun reserve(book: Book) {
        if (book.id in _reservationStatuses.value || book.id in _reservationInProgress.value) return

        val generation = memberGeneration
        _reservationInProgress.value = _reservationInProgress.value + book.id
        viewModelScope.launch {
            try {
                when (val result = libraryRepository.reserve(book)) {
                    is OperationResult.Success -> {
                        if (generation == memberGeneration) {
                            _reservationStatuses.value =
                                _reservationStatuses.value + (book.id to result.value.status)
                            _events.emit("Your reservation is active.")
                            refreshReservationViews(book.id)
                        }
                    }
                    is OperationResult.Failure -> {
                        if (generation == memberGeneration) {
                            _events.emit(result.message)
                            refreshReservationViews(book.id)
                        }
                    }
                }
            } finally {
                if (generation == memberGeneration) {
                    _reservationInProgress.value = _reservationInProgress.value - book.id
                }
            }
        }
    }

    fun cancelReservation(reservation: Reservation) {
        if (reservation.id in _reservationActionsInProgress.value) return
        val generation = memberGeneration
        _reservationActionsInProgress.value =
            _reservationActionsInProgress.value + reservation.id
        viewModelScope.launch {
            try {
                when (val result = libraryRepository.cancelReservation(reservation)) {
                    is OperationResult.Success -> {
                        if (generation == memberGeneration) {
                            _reservationStatuses.value =
                                _reservationStatuses.value - reservation.bookId
                            updateConfirmedCancellation(reservation)
                            _events.emit("Reservation cancelled successfully.")
                            refreshReservationViews(reservation.bookId)
                        }
                    }
                    is OperationResult.Failure -> {
                        if (generation == memberGeneration) {
                            _events.emit(result.message)
                            refreshReservationViews(reservation.bookId)
                        }
                    }
                }
            } finally {
                if (generation == memberGeneration) {
                    _reservationActionsInProgress.value =
                        _reservationActionsInProgress.value - reservation.id
                }
            }
        }
    }

    private fun refreshReservationViews(bookId: String) {
        loadCatalog(reset = true, keepPrevious = true)
        loadMemberData()
        val displayedBook = (_bookDetailsState.value as? UiState.Success)?.value
        if (displayedBook?.id == bookId) loadBookDetails(bookId)
    }

    private fun updateConfirmedCancellation(reservation: Reservation) {
        val current = _loansState.value as? UiState.Success ?: return
        val updatedReservations = current.value.reservations.map {
            if (it.id == reservation.id) {
                it.copy(status = ReservationStatus.CANCELLED)
            } else {
                it
            }
        }
        _loansState.value = UiState.Success(
            current.value.copy(reservations = updatedReservations)
        )
    }

    fun renewLoan(loan: Loan) {
        if (loan.id in _loanRenewalsInProgress.value) return
        val generation = memberGeneration
        _loanRenewalsInProgress.value = _loanRenewalsInProgress.value + loan.id
        viewModelScope.launch {
            try {
                when (val result = libraryRepository.renewLoan(loan)) {
                    is OperationResult.Success -> {
                        if (generation == memberGeneration) {
                            _events.emit("Loan renewed.")
                            loadMemberData()
                        }
                    }
                    is OperationResult.Failure -> {
                        if (generation == memberGeneration) {
                            _events.emit(result.message)
                            loadMemberData()
                        }
                    }
                }
            } finally {
                if (generation == memberGeneration) {
                    _loanRenewalsInProgress.value = _loanRenewalsInProgress.value - loan.id
                }
            }
        }
    }

    private fun loadCatalog(reset: Boolean, keepPrevious: Boolean = false) {
        if (reset) {
            catalogGeneration++
            catalogLoadJob?.cancel()
            currentPage = 0
            hasMorePages = true
            _hasMoreCatalogPages.value = true
            if (!keepPrevious || _catalogState.value !is UiState.Success) {
                _catalogState.value = UiState.Loading
            }
        } else if (isLoadingPage || !hasMorePages) {
            return
        }

        val generation = catalogGeneration
        val query = _searchQuery.value
        val categoryId = _selectedCategoryId.value
        val targetPage = currentPage
        isLoadingPage = true
        _isCatalogPageLoading.value = true

        catalogLoadJob = viewModelScope.launch {
            try {
                when (
                    val result = libraryRepository.fetchCatalogPage(
                        query,
                        categoryId,
                        targetPage,
                        pageSize
                    )
                ) {
                    is OperationResult.Success -> {
                        if (generation != catalogGeneration) return@launch
                        val previous = if (reset) {
                            emptyList()
                        } else {
                            (_catalogState.value as? UiState.Success)?.value.orEmpty()
                        }
                        val books = (previous + result.value).distinctBy(Book::id)
                        _catalogState.value =
                            if (books.isEmpty()) UiState.Empty else UiState.Success(books)
                        currentPage = targetPage + 1
                        hasMorePages = result.value.size == pageSize
                        _hasMoreCatalogPages.value = hasMorePages
                    }
                    is OperationResult.Failure -> {
                        if (generation == catalogGeneration) {
                            _catalogState.value = UiState.Error(result.message)
                        }
                    }
                }
            } finally {
                if (generation == catalogGeneration) {
                    isLoadingPage = false
                    _isCatalogPageLoading.value = false
                }
            }
        }
    }

    private suspend fun loadLoansAndReservations(
        generation: Long,
        requestId: Long
    ) {
        if (generation != memberGeneration || requestId != memberDataRequestId) return
        if (_loansState.value !is UiState.Success) _loansState.value = UiState.Loading

        try {
            val (profile, dashboard, loans, reservations, sanctions) = coroutineScope {
                val profileDeferred = async { libraryRepository.fetchProfile() }
                val dashboardDeferred = async { libraryRepository.fetchDashboard() }
                val loansDeferred = async { libraryRepository.fetchLoans() }
                val reservationsDeferred = async { libraryRepository.fetchReservations() }
                val sanctionsDeferred = async { libraryRepository.fetchActiveSanctions() }
                MemberRepositoryResults(
                    profileDeferred.await(),
                    dashboardDeferred.await(),
                    loansDeferred.await(),
                    reservationsDeferred.await(),
                    sanctionsDeferred.await()
                )
            }
            if (generation != memberGeneration || requestId != memberDataRequestId) return

            val failures = listOf(profile, dashboard, loans, reservations, sanctions)
                .filterIsInstance<OperationResult.Failure>()
            if (failures.isNotEmpty()) {
                val message = failures.joinToString(separator = "\n") { it.message }
                _loansState.value = UiState.Error(message)
                return
            }

            val profileValue = profile.valueOrThrow()
            val dashboardValue = dashboard.valueOrThrow()
            val loansValue = loans.valueOrThrow()
            val reservationsValue = reservations.valueOrThrow()
            val sanctionsValue = sanctions.valueOrThrow()
            _reservationStatuses.value = reservationsValue
                .filter {
                    it.status == ReservationStatus.PENDING ||
                        it.status == ReservationStatus.READY_FOR_PICKUP
                }
                .associate { it.bookId to it.status }
            val data = MemberLoansData(
                profile = profileValue,
                dashboard = dashboardValue,
                loans = loansValue,
                reservations = reservationsValue,
                activeSanctions = sanctionsValue
            )
            _loansState.value = UiState.Success(data)
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (error: Exception) {
            if (generation == memberGeneration && requestId == memberDataRequestId) {
                _loansState.value = UiState.Error(
                    error.message ?: "Couldn't refresh your library data. Try again."
                )
            }
        }
    }

    private fun <T> OperationResult<T>.valueOrThrow(): T = when (this) {
        is OperationResult.Success -> value
        is OperationResult.Failure -> error(message)
    }
}
