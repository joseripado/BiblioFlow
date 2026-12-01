package com.biblioflow.mobile.ui.navigation

import kotlinx.serialization.descriptors.PrimitiveKind
import org.junit.Assert.assertEquals
import org.junit.Test

class BookDetailsRouteTest {
    @Test
    fun bookDetailsRouteUsesAStringIdentifierArgument() {
        val route = BookDetailsRoute("book-1")

        assertEquals("book-1", route.bookId)
        assertEquals(
            PrimitiveKind.STRING,
            BookDetailsRoute.serializer().descriptor.getElementDescriptor(0).kind
        )
    }
}
