package com.biblioflow.mobile.presentation.startup

import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.ViewModelProvider.NewInstanceFactory
import com.biblioflow.mobile.data.AppContainer
import com.biblioflow.mobile.data.SupabaseConfigurationException
import com.biblioflow.mobile.presentation.MainDispatcherRule
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class StartupViewModelTest {
    @get:Rule
    val mainDispatcherRule = MainDispatcherRule()

    @Test
    fun successfulInitializationPublishesTheContainerOnce() =
        runTest(mainDispatcherRule.dispatcher) {
            val container = FakeAppContainer()
            var attempts = 0
            val viewModel = StartupViewModel(
                appContainerFactory = {
                    attempts++
                    container
                },
                initializationDispatcher = mainDispatcherRule.dispatcher
            )

            assertEquals(StartupState.Initializing, viewModel.state.value)
            viewModel.initialize()
            advanceUntilIdle()

            val state = viewModel.state.value
            assertTrue(state is StartupState.Ready)
            assertSame(container, (state as StartupState.Ready).appContainer)
            assertEquals(1, attempts)

            viewModel.initialize()
            advanceUntilIdle()
            assertEquals(1, attempts)
        }

    @Test
    fun configurationFailureIsVisibleAndRetryCanRecover() =
        runTest(mainDispatcherRule.dispatcher) {
            val container = FakeAppContainer()
            var attempts = 0
            val viewModel = StartupViewModel(
                appContainerFactory = {
                    attempts++
                    if (attempts == 1) {
                        throw SupabaseConfigurationException(
                            "Supabase publishable key is missing or invalid."
                        )
                    }
                    container
                },
                initializationDispatcher = mainDispatcherRule.dispatcher
            )

            viewModel.initialize()
            advanceUntilIdle()
            assertEquals(
                StartupState.Error("Supabase publishable key is missing or invalid."),
                viewModel.state.value
            )

            viewModel.retry()
            advanceUntilIdle()

            assertTrue(viewModel.state.value is StartupState.Ready)
            assertEquals(2, attempts)
        }

    @Test
    fun unexpectedInitializationFailureProducesRetryableError() =
        runTest(mainDispatcherRule.dispatcher) {
            val viewModel = StartupViewModel(
                appContainerFactory = { error("SDK initialization failed") },
                initializationDispatcher = mainDispatcherRule.dispatcher
            )

            viewModel.initialize()
            advanceUntilIdle()

            assertEquals(
                "BiblioFlow couldn't initialize its secure connection. Check your connection and configuration, then retry.",
                (viewModel.state.value as StartupState.Error).message
            )
        }
}

private class FakeAppContainer : AppContainer {
    override val authViewModelFactory: ViewModelProvider.Factory = NewInstanceFactory()
    override val memberViewModelFactory: ViewModelProvider.Factory = NewInstanceFactory()
}
