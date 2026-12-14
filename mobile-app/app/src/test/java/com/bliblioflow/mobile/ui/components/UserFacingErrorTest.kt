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
    fun networkFailuresAreNotHiddenByTheOperationFallback() {
        assertEquals(
            "Connection error. Please check your internet connection and try again.",
            userFacingError("Load catalog failed: Network unavailable")
        )
        assertEquals(
            "Connection error. Please check your internet connection and try again.",
            userFacingError("Sign in failed: Unable to resolve host")
        )
    }

    @Test
    fun reservationBusinessAndPermissionErrorsKeepTheirMeaning() {
        assertEquals(
            "You already have an active reservation for this book.",
            userFacingError(
                "Reserve book failed: There is already an active reservation for this book"
            )
        )
        assertEquals(
            "You do not have permission to perform this action.",
            userFacingError("Cancel reservation failed: You cannot cancel this reservation")
        )
        assertEquals(
            "The reservation could not be found.",
            userFacingError("Cancel reservation failed: Reservation not found")
        )
        assertEquals(
            "This reservation has already been cancelled or can no longer be cancelled.",
            userFacingError(
                "Cancel reservation failed: Only pending or ready reservations can be cancelled"
            )
        )
    }

    @Test
    fun sanctionErrorsHaveSpecificMemberGuidance() {
        assertEquals(
            "An active account sanction prevents this operation. Please contact your library.",
            userFacingError("Renew loan failed: Active sanction prevents renewal")
        )
        assertEquals(
            "An active account sanction prevents reservations. Please contact your library.",
            userFacingError(
                "Reserve book failed: Account has an active sanction and cannot create reservations"
            )
        )
    }

    @Test
    fun expiredSessionTakesPrecedenceOverGenericRepositoryAction() {
        assertEquals(
            "Your session has expired. Please sign in again.",
            userFacingError(
                "Load profile failed: Your session has expired. Sign in again to continue."
            )
        )
    }

    @Test
    fun localValidationMessagesRemainSpecific() {
        assertEquals("Enter your email address.", userFacingError("Enter your email address."))
    }
}
