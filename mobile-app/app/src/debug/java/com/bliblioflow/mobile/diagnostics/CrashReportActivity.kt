package com.biblioflow.mobile.diagnostics

import android.app.Activity
import android.content.Intent
import android.graphics.Typeface
import android.os.Bundle
import android.view.ViewGroup
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import java.io.IOException

class CrashReportActivity : Activity() {
    private var report: String? = null
    private var reportReadFailed = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        report = try {
            StartupCrashDiagnostics.read(this)
        } catch (_: IOException) {
            reportReadFailed = true
            null
        }
        showReport()
    }

    private fun showReport() {
        val content = report
        val reportText = TextView(this).apply {
            text = when {
                reportReadFailed -> "The saved crash report could not be read."
                content != null -> content
                else -> "No crash report is available. If BiblioFlow still closes immediately, launch it once more and return here."
            }
            textSize = 13f
            typeface = Typeface.MONOSPACE
            setTextIsSelectable(true)
        }
        val shareButton = Button(this).apply {
            text = "Share sanitized crash report"
            isEnabled = content != null
            setOnClickListener {
                content?.let(::shareReport)
            }
        }
        val clearButton = Button(this).apply {
            text = "Clear report"
            isEnabled = content != null
            setOnClickListener {
                if (StartupCrashDiagnostics.clear(this@CrashReportActivity)) {
                    report = null
                    showReport()
                }
            }
        }
        val openAppButton = Button(this).apply {
            text = "Open BiblioFlow"
            setOnClickListener {
                startActivity(
                    Intent().setClassName(
                        packageName,
                        "com.biblioflow.mobile.MainActivity"
                    )
                )
            }
        }
        val scrollView = ScrollView(this).apply {
            addView(
                reportText,
                ViewGroup.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.WRAP_CONTENT
                )
            )
        }
        setContentView(
            LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(32, 32, 32, 32)
                addView(
                    TextView(this@CrashReportActivity).apply {
                        text = "BiblioFlow diagnostics"
                        textSize = 22f
                    }
                )
                addView(
                    scrollView,
                    LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT,
                        0,
                        1f
                    )
                )
                addView(shareButton)
                addView(clearButton)
                addView(openAppButton)
            }
        )
    }

    private fun shareReport(text: String) {
        val sendIntent = Intent(Intent.ACTION_SEND).apply {
            type = "text/plain"
            putExtra(Intent.EXTRA_SUBJECT, "BiblioFlow debug crash report")
            putExtra(Intent.EXTRA_TEXT, text)
        }
        startActivity(Intent.createChooser(sendIntent, "Share diagnostic report"))
    }
}
