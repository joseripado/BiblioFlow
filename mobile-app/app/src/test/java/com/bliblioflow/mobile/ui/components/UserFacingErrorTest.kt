package com.biblioflow.mobile.ui.components

import org.junit.Assert.assertEquals
import org.junit.Test

class UserFacingErrorTest {
    @Test
    fun backendDetailsAreReplacedWithActionableMemberCopy() {
        assertEquals(
            "We couldn't load the catalog right now. Check your connection and try again.",
            userFacingError("Load catalog failed: PGRST123 internal database detail")
        )
    }

    @Test
    fun localValidationMessagesRemainSpecific() {
        assertEquals("Enter your email address.", userFacingError("Enter your email address."))
    }
}
