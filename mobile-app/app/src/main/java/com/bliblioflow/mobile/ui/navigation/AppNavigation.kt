package com.biblioflow.mobile.ui.navigation

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NavHostController
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.currentBackStackEntryAsState
import androidx.navigation.compose.rememberNavController
import androidx.navigation.toRoute
import com.biblioflow.mobile.domain.result.UiState
import com.biblioflow.mobile.presentation.auth.AuthViewModel
import com.biblioflow.mobile.presentation.member.MemberViewModel
import com.biblioflow.mobile.ui.components.BrandedLoadingScreen
import com.biblioflow.mobile.ui.components.CenteredMessage
import com.biblioflow.mobile.ui.components.MemberTab
import com.biblioflow.mobile.ui.components.userFacingError
import com.biblioflow.mobile.ui.screens.BookDetailsScreen
import com.biblioflow.mobile.ui.screens.CatalogScreen
import com.biblioflow.mobile.ui.screens.HomeScreen
import com.biblioflow.mobile.ui.screens.LoginScreen
import com.biblioflow.mobile.ui.screens.MyLoansScreen
import com.biblioflow.mobile.ui.screens.PasswordRecoveryScreen
import com.biblioflow.mobile.ui.screens.ProfileScreen
import com.biblioflow.mobile.ui.theme.ThemeMode
import kotlinx.serialization.Serializable

@Serializable
data object LoginRoute

@Serializable
data object HomeRoute

@Serializable
data object CatalogRoute

@Serializable
data object LoansRoute

@Serializable
data object ProfileRoute

@Serializable
data class BookDetailsRoute(val bookId: String)

@Serializable
data object PasswordRecoveryRoute

@Composable
fun BiblioFlowNavigation(
    authViewModel: AuthViewModel,
    memberViewModel: MemberViewModel,
    themeMode: ThemeMode,
    onThemeModeChanged: (ThemeMode) -> Unit,
    modifier: Modifier = Modifier,
    authRedirectPending: Boolean = false,
    navController: NavHostController = rememberNavController()
) {
    val authState by authViewModel.sessionState.collectAsStateWithLifecycle()
    val passwordRecoveryRequired by authViewModel.passwordRecoveryRequired.collectAsStateWithLifecycle()
    val isHandlingAuthRedirect by authViewModel.isHandlingAuthRedirect.collectAsStateWithLifecycle()
    val backStackEntry by navController.currentBackStackEntryAsState()
    val currentRoute = backStackEntry?.destination?.route
    val snackbarHostState = remember { SnackbarHostState() }
    var wasAuthenticated by remember { mutableStateOf(false) }

    LaunchedEffect(authViewModel) {
        authViewModel.events.collect { snackbarHostState.showSnackbar(userFacingError(it)) }
    }
    LaunchedEffect(memberViewModel) {
        memberViewModel.events.collect { snackbarHostState.showSnackbar(userFacingError(it)) }
    }
    LaunchedEffect(
        authState,
        currentRoute,
        passwordRecoveryRequired,
        isHandlingAuthRedirect,
        authRedirectPending
    ) {
        if (authRedirectPending || isHandlingAuthRedirect) return@LaunchedEffect
        if (passwordRecoveryRequired) {
            if (currentRoute != passwordRecoveryRouteName()) {
                navController.navigate(PasswordRecoveryRoute) {
                    popUpTo(navController.graph.id) { inclusive = true }
                    launchSingleTop = true
                }
            }
            return@LaunchedEffect
        }

        when (authState) {
            is UiState.Success -> {
                if (!wasAuthenticated) {
                    wasAuthenticated = true
                    memberViewModel.start()
                    memberViewModel.loadCategories()
                    memberViewModel.loadMemberData()
                }
                if (
                    currentRoute == loginRouteName() ||
                    currentRoute == passwordRecoveryRouteName()
                ) {
                    navController.navigate(HomeRoute) {
                        popUpTo(navController.graph.id) { inclusive = true }
                        launchSingleTop = true
                    }
                }
            }
            UiState.Empty, is UiState.Error -> {
                if (wasAuthenticated) {
                    wasAuthenticated = false
                    memberViewModel.clearMemberData()
                }
                if (currentRoute != loginRouteName()) {
                    navController.navigate(LoginRoute) {
                        popUpTo(navController.graph.id) { inclusive = true }
                        launchSingleTop = true
                    }
                }
            }
            UiState.Loading -> Unit
        }
    }

    if (authState == UiState.Loading || authRedirectPending || isHandlingAuthRedirect) {
        BrandedLoadingScreen(modifier = modifier.fillMaxSize())
    } else {
        Box(modifier = modifier.fillMaxSize()) {
            NavHost(
                navController = navController,
                startDestination = LoginRoute,
                modifier = Modifier.fillMaxSize()
            ) {
                composable<LoginRoute> {
                    LoginScreen(authViewModel)
                }
                composable<PasswordRecoveryRoute> {
                    PasswordRecoveryScreen(authViewModel)
                }
                composable<HomeRoute> {
                    if (authState is UiState.Success) {
                        HomeScreen(memberViewModel, navController)
                    } else {
                        CenteredMessage("Restoring your secure session…", isLoading = true)
                    }
                }
                composable<CatalogRoute> {
                    if (authState is UiState.Success) {
                        CatalogScreen(
                            viewModel = memberViewModel,
                            navController = navController,
                            onBookSelected = { book ->
                                navController.navigate(BookDetailsRoute(book.id))
                            }
                        )
                    } else {
                        CenteredMessage("Restoring your secure session…", isLoading = true)
                    }
                }
                composable<BookDetailsRoute> { entry ->
                    if (authState is UiState.Success) {
                        val route = entry.toRoute<BookDetailsRoute>()
                        BookDetailsScreen(
                            bookId = route.bookId,
                            viewModel = memberViewModel,
                            navController = navController,
                            onBack = { navController.popBackStack() }
                        )
                    } else {
                        CenteredMessage("Restoring your secure session…", isLoading = true)
                    }
                }
                composable<LoansRoute> {
                    if (authState is UiState.Success) {
                        MyLoansScreen(
                            viewModel = memberViewModel,
                            navController = navController
                        )
                    } else {
                        CenteredMessage("Restoring your secure session…", isLoading = true)
                    }
                }
                composable<ProfileRoute> {
                    if (authState is UiState.Success) {
                        ProfileScreen(
                            viewModel = memberViewModel,
                            navController = navController,
                            themeMode = themeMode,
                            onThemeModeChanged = onThemeModeChanged,
                            onSignOut = authViewModel::signOut,
                            onRequestPasswordReset = authViewModel::requestPasswordReset
                        )
                    } else {
                        CenteredMessage("Restoring your secure session…", isLoading = true)
                    }
                }
            }

            SnackbarHost(
                hostState = snackbarHostState,
                modifier = Modifier.align(Alignment.BottomCenter)
            )
        }
    }
}

fun NavHostController.navigateToMemberTab(tab: MemberTab) {
    val destination = when (tab) {
        MemberTab.HOME -> HomeRoute
        MemberTab.EXPLORE -> CatalogRoute
        MemberTab.LIBRARY -> LoansRoute
        MemberTab.PROFILE -> ProfileRoute
    }
    navigate(destination) {
        popUpTo(graph.id)
        launchSingleTop = true
    }
}

private fun loginRouteName(): String = LoginRoute.serializer().descriptor.serialName

private fun passwordRecoveryRouteName(): String =
    PasswordRecoveryRoute.serializer().descriptor.serialName
