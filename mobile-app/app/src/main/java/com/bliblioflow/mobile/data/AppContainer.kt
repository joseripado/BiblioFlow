package com.biblioflow.mobile.data

import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import com.biblioflow.mobile.data.dao.DaoFactory
import com.biblioflow.mobile.data.repository.SupabaseAuthRepository
import com.biblioflow.mobile.data.repository.SupabaseLibraryRepository
import com.biblioflow.mobile.presentation.auth.AuthViewModel
import com.biblioflow.mobile.presentation.member.MemberViewModel

interface AppContainer {
    val authViewModelFactory: ViewModelProvider.Factory
    val memberViewModelFactory: ViewModelProvider.Factory
}

class SupabaseAppContainer : AppContainer {
    private val supabaseClient = SupabaseClientFactory.instance
    private val daos = DaoFactory(supabaseClient).create()
    private val authRepository = SupabaseAuthRepository(supabaseClient)
    private val libraryRepository = SupabaseLibraryRepository(daos)

    override val authViewModelFactory: ViewModelProvider.Factory = viewModelFactory {
        AuthViewModel(authRepository)
    }

    override val memberViewModelFactory: ViewModelProvider.Factory = viewModelFactory {
        MemberViewModel(libraryRepository)
    }

    private fun <T : ViewModel> viewModelFactory(
        create: () -> T
    ): ViewModelProvider.Factory = object : ViewModelProvider.Factory {
        @Suppress("UNCHECKED_CAST")
        override fun <VM : ViewModel> create(modelClass: Class<VM>): VM {
            val instance = create()
            require(modelClass.isInstance(instance)) {
                "Unsupported ViewModel type: ${modelClass.name}"
            }
            return instance as VM
        }
    }
}
