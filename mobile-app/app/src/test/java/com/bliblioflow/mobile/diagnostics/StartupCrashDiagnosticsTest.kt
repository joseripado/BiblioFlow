package com.biblioflow.mobile.diagnostics

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class StartupCrashDiagnosticsTest {
    @Test
    fun crashReportKeepsExceptionAndFramesButRedactsSecretsAndPersonalIdentifiers() {
        val secret = "sb_publishable_test_key_0123456789"
        val token = "eyJabcdefghijk.eyJklmnopqrst.eyJuvwxyz123456"
        val exception = IllegalStateException(
            "Auth failed password=hunter2 token=$token email=reader@example.test " +
                "user=934a78ad-6952-41f8-8560-0013e8432702 key=$secret"
        )

        val report = StartupCrashDiagnostics.formatReport(
            threadName = "main",
            error = exception,
            timestamp = "2026-12-01T14:00:00Z"
        )

        assertTrue(report.contains("java.lang.IllegalStateException"))
        assertTrue(report.contains("StartupCrashDiagnosticsTest"))
        assertTrue(report.contains("[REDACTED_KEY]"))
        assertTrue(report.contains("[REDACTED_TOKEN]"))
        assertTrue(report.contains("[REDACTED_EMAIL]"))
        assertTrue(report.contains("[REDACTED_ID]"))
        assertFalse(report.contains(secret))
        assertFalse(report.contains(token))
        assertFalse(report.contains("hunter2"))
        assertFalse(report.contains("reader@example.test"))
        assertFalse(report.contains("934a78ad-6952-41f8-8560-0013e8432702"))
    }
}
