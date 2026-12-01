package com.biblioflow.mobile.ui.components

import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.MenuBook
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.Person
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.Icon
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable

enum class MemberTab(val label: String) {
    HOME("Home"),
    EXPLORE("Explore"),
    LIBRARY("My library"),
    PROFILE("Profile")
}

@Composable
fun MemberBottomBar(
    selectedTab: MemberTab,
    onTabSelected: (MemberTab) -> Unit
) {
    NavigationBar {
        MemberTab.entries.forEach { tab ->
            NavigationBarItem(
                selected = selectedTab == tab,
                onClick = { onTabSelected(tab) },
                icon = {
                    Icon(
                        imageVector = when (tab) {
                            MemberTab.HOME -> Icons.Default.Home
                            MemberTab.EXPLORE -> Icons.Default.Search
                            MemberTab.LIBRARY -> Icons.AutoMirrored.Filled.MenuBook
                            MemberTab.PROFILE -> Icons.Default.Person
                        },
                        contentDescription = null
                    )
                },
                label = { Text(tab.label) }
            )
        }
    }
}
