package com.biblioflow.mobile.diagnostics

import android.app.Application
import android.content.Context
import android.os.Process
import java.io.IOException
import kotlin.system.exitProcess

class DiagnosticApplication : Application() {
    override fun attachBaseContext(base: Context) {
        super.attachBaseContext(base)

        val previousHandler = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, error ->
            try {
                StartupCrashDiagnostics.persist(this, thread, error)
            } catch (_: IOException) {
                // Preserve the original crash handling if diagnostic storage is unavailable.
            }

            if (previousHandler != null) {
                previousHandler.uncaughtException(thread, error)
            } else {
                Process.killProcess(Process.myPid())
                exitProcess(10)
            }
        }
    }
}
