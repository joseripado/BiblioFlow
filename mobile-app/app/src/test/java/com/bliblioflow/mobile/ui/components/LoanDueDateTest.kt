package com.biblioflow.mobile.ui.components

import com.biblioflow.mobile.domain.model.Loan
import com.biblioflow.mobile.domain.model.LoanStatus
import java.time.LocalDate
import java.time.ZoneId
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class LoanDueDateTest {
    private val today = LocalDate.of(2026, 12, 3)
    private val utc = ZoneId.of("UTC")

    @Test
    fun dueDateOnTheNextCalendarDayIsNotReportedAsDueToday() {
        val loan = loanDueAt("2026-12-04T10:00:00Z")

        assertEquals(1L, loan.daysUntilDue(today, utc))
    }

    @Test
    fun dueDateLaterOnTheSameCalendarDayIsReportedAsDueToday() {
        val loan = loanDueAt("2026-12-03T23:59:00Z")

        assertEquals(0L, loan.daysUntilDue(today, utc))
    }

    @Test
    fun invalidDueDateHasNoCalendarDayValue() {
        val loan = loanDueAt("not-a-date")

        assertNull(loan.daysUntilDue(today, utc))
    }

    private fun loanDueAt(dueDate: String) = Loan(
        id = "loan-1",
        loanDate = "2026-12-01T10:00:00Z",
        dueDate = dueDate,
        status = LoanStatus.ACTIVE
    )
}
