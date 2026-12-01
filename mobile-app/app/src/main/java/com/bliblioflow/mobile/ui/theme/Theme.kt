package com.biblioflow.mobile.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.shape.RoundedCornerShape

enum class ThemeMode(val preferenceValue: String) {
    SYSTEM("system"),
    LIGHT("light"),
    DARK("dark")
}

private val LightColorScheme = lightColorScheme(
    primary = Walnut,
    onPrimary = Color.White,
    primaryContainer = Color(0xFFF0DED4),
    onPrimaryContainer = WalnutDark,
    secondary = Sage,
    onSecondary = Color.White,
    secondaryContainer = Color(0xFFE0E9DE),
    onSecondaryContainer = Color(0xFF243629),
    tertiary = Terracotta,
    background = Paper,
    surface = SurfaceLight,
    onSurface = Ink,
    surfaceVariant = Color(0xFFEDE7DE),
    onSurfaceVariant = Color(0xFF514943),
    outline = Color(0xFF82776F),
    error = ErrorLight
)

private val DarkColorScheme = darkColorScheme(
    primary = WalnutLight,
    onPrimary = WalnutDark,
    primaryContainer = WalnutContainerDark,
    onPrimaryContainer = Color(0xFFF7DED2),
    secondary = SageLight,
    onSecondary = Color(0xFF26372A),
    secondaryContainer = Color(0xFF3B5140),
    onSecondaryContainer = Color(0xFFD4E7D2),
    tertiary = Color(0xFFF2B99E),
    background = PaperDark,
    surface = SurfaceDark,
    onSurface = InkDark,
    surfaceVariant = Color(0xFF39342F),
    onSurfaceVariant = Color(0xFFD2C7BD),
    outline = Color(0xFF9B8F85),
    error = ErrorDark
)

private val BiblioFlowTypography = Typography(
    headlineLarge = Typography().headlineLarge.copy(
        fontFamily = FontFamily.Serif,
        fontWeight = FontWeight.SemiBold
    ),
    headlineMedium = Typography().headlineMedium.copy(
        fontFamily = FontFamily.Serif,
        fontWeight = FontWeight.SemiBold
    ),
    titleLarge = Typography().titleLarge.copy(fontWeight = FontWeight.SemiBold),
    titleMedium = Typography().titleMedium.copy(fontWeight = FontWeight.SemiBold)
)

private val BiblioFlowShapes = Shapes(
    extraSmall = RoundedCornerShape(8.dp),
    small = RoundedCornerShape(12.dp),
    medium = RoundedCornerShape(18.dp),
    large = RoundedCornerShape(24.dp),
    extraLarge = RoundedCornerShape(32.dp)
)

@Composable
fun BiblioFlowTheme(
    themeMode: ThemeMode = ThemeMode.SYSTEM,
    content: @Composable () -> Unit
) {
    val darkTheme = when (themeMode) {
        ThemeMode.SYSTEM -> isSystemInDarkTheme()
        ThemeMode.LIGHT -> false
        ThemeMode.DARK -> true
    }

    MaterialTheme(
        colorScheme = if (darkTheme) DarkColorScheme else LightColorScheme,
        typography = BiblioFlowTypography,
        shapes = BiblioFlowShapes,
        content = content
    )
}
