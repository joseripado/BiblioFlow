package com.biblioflow.mobile.ui.components

import com.biblioflow.mobile.domain.model.Loan
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.temporal.ChronoUnit

internal fun Loan.daysUntilDue(
    today: LocalDate = LocalDate.now(),
    zoneId: ZoneId = ZoneId.systemDefault()
): Long? = try {
    val dueDay = Instant.parse(this.dueDate).atZone(zoneId).toLocalDate()
    ChronoUnit.DAYS.between(today, dueDay)
} catch (_: java.time.format.DateTimeParseException) {
    null
}
