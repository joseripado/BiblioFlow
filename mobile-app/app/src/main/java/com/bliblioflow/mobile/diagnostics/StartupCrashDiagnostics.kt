package com.biblioflow.mobile.diagnostics

import android.content.Context
import java.io.PrintWriter
import java.io.StringWriter
import java.time.Instant

object StartupCrashDiagnostics {
    private const val REPORT_FILE = "biblioflow-debug-crash.txt"

    fun persist(context: Context, thread: Thread, error: Throwable) {
        val report = formatReport(thread.name, error, Instant.now().toString())
        context.openFileOutput(REPORT_FILE, Context.MODE_PRIVATE).use { output ->
            output.write(report.toByteArray(Charsets.UTF_8))
        }
    }

    fun read(context: Context): String? {
        val reportFile = context.getFileStreamPath(REPORT_FILE)
        return if (reportFile.isFile) reportFile.readText(Charsets.UTF_8) else null
    }

    fun clear(context: Context): Boolean {
        val reportFile = context.getFileStreamPath(REPORT_FILE)
        return !reportFile.exists() || context.deleteFile(REPORT_FILE)
    }

    internal fun formatReport(threadName: String, error: Throwable, timestamp: String): String {
        val stackTrace = StringWriter().also { writer ->
            PrintWriter(writer).use(error::printStackTrace)
        }.toString()
        return redact(
            buildString {
                appendLine("BiblioFlow debug crash report")
                appendLine("Captured: $timestamp")
                appendLine("Thread: $threadName")
                appendLine()
                append(stackTrace)
            }
        )
    }

    internal fun redact(text: String): String {
        var sanitized = text
        sanitized = secretKeyPattern.replace(sanitized, "[REDACTED_KEY]")
        sanitized = jwtPattern.replace(sanitized, "[REDACTED_TOKEN]")
        sanitized = sensitiveAssignmentPattern.replace(sanitized) { match ->
            "${match.groupValues[1]}[REDACTED]"
        }
        sanitized = emailPattern.replace(sanitized, "[REDACTED_EMAIL]")
        sanitized = uuidPattern.replace(sanitized, "[REDACTED_ID]")
        return sanitized
    }

    private val secretKeyPattern =
        Regex("""\bsb_(?:publishable|secret)_[A-Za-z0-9_-]+\b""", RegexOption.IGNORE_CASE)
    private val jwtPattern =
        Regex("""\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b""")
    private val sensitiveAssignmentPattern = Regex(
        """(?i)\b(password|passwd|passcode|access[_-]?token|refresh[_-]?token|authorization|api[_-]?key|publishable[_-]?key|service[_-]?role|secret)\b\s*[:=]\s*("[^"]*"|'[^']*'|[^\s,;&]+)"""
    )
    private val emailPattern =
        Regex("""\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b""", RegexOption.IGNORE_CASE)
    private val uuidPattern = Regex(
        """\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b""",
        RegexOption.IGNORE_CASE
    )
}
