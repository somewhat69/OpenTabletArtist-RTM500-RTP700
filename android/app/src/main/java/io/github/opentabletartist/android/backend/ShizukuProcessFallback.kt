package io.github.opentabletartist.android.backend

import android.annotation.SuppressLint
import java.io.BufferedOutputStream
import java.io.BufferedReader
import java.io.DataOutputStream
import java.io.InputStreamReader
import java.lang.reflect.Method
import java.util.concurrent.TimeUnit

/**
 * Invokes `rikka.shizuku.Shizuku.newProcess` reflectively to spawn shell/app_process tools
 * directly under uid=2000 when `Shizuku.bindUserService` hangs or fails (e.g. Android 16).
 */
object ShizukuProcessFallback {

    class PipeSession(
        private val process: Process,
        private val out: DataOutputStream
    ) {
        private val lock = Any()

        fun sendStylus(
            x: Int,
            y: Int,
            pressure: Int,
            tiltX: Int,
            tiltY: Int,
            inRange: Boolean,
            tipDown: Boolean,
            btn1: Boolean,
            btn2: Boolean
        ) {
            synchronized(lock) {
                runCatching {
                    PipeBridgeProtocol.writeStylus(
                        out,
                        PipeBridgeProtocol.StylusCmd(x, y, pressure, tiltX, tiltY, inRange, tipDown, btn1, btn2)
                    )
                }
            }
        }

        fun sendMouse(buttonMask: Int, dx: Int, dy: Int, wheelDelta: Int) {
            synchronized(lock) {
                runCatching { PipeBridgeProtocol.writeMouse(out, buttonMask, dx, dy, wheelDelta) }
            }
        }

        fun sendKey(modifiers: Int, hidKeyCode: Int) {
            synchronized(lock) {
                runCatching { PipeBridgeProtocol.writeKeyboard(out, modifiers, hidKeyCode) }
            }
        }

        fun close() {
            synchronized(lock) {
                runCatching { PipeBridgeProtocol.writeQuit(out) }
                runCatching { out.close() }
                runCatching { process.destroy() }
            }
        }
    }

    @SuppressLint("PrivateApi")
    private fun findNewProcessMethod(): Method? {
        return runCatching {
            Class.forName("rikka.shizuku.Shizuku").getDeclaredMethod(
                "newProcess",
                Array<String>::class.java,
                Array<String>::class.java,
                String::class.java
            ).apply { isAccessible = true }
        }.getOrNull()
    }

    fun startNewProcess(cmd: Array<String>): Process? {
        val m = findNewProcessMethod() ?: return null
        return runCatching { m.invoke(null, cmd, null, null) as? Process }.getOrNull()
    }

    fun runProbe(apkPath: String?): String {
        val shellCmd = buildString {
            append("echo '=== Shizuku newProcess Shell ==='; ")
            append("id; ")
            append("ls -l /dev/uhid /dev/uinput /dev/hidraw* /dev/bus/usb/*/* 2>&1; ")
            if (!apkPath.isNullOrBlank()) {
                append("export CLASSPATH=\"$apkPath\"; ")
                append("app_process / io.github.opentabletartist.android.backend.StandaloneDaemonMain --probe 2>&1")
            }
        }

        val proc = startNewProcess(arrayOf("sh", "-c", shellCmd))
            ?: return "Shizuku.newProcess unavailable via reflection."

        return runCatching {
            val outText = proc.inputStream.bufferedReader().readText()
            val errText = proc.errorStream.bufferedReader().readText()
            proc.waitFor()
            buildString {
                if (outText.isNotBlank()) appendLine(outText.trim())
                if (errText.isNotBlank()) appendLine("stderr: ${errText.trim()}")
            }.ifBlank { "(no output from newProcess)" }
        }.getOrElse {
            runCatching { proc.destroy() }
            "newProcess read error: ${it.javaClass.simpleName}: ${it.message}"
        }
    }

    fun startPipeBridge(
        apkPath: String,
        maxX: Int,
        maxY: Int,
        maxPressure: Int,
        screenWidth: Int,
        screenHeight: Int,
        backendPreference: Int
    ): Pair<PipeSession?, String> {
        val shellCmd =
            "export CLASSPATH=\"$apkPath\"; exec app_process / " +
            "io.github.opentabletartist.android.backend.StandaloneDaemonMain " +
            "--serve $maxX $maxY $maxPressure $screenWidth $screenHeight $backendPreference"

        val proc = startNewProcess(arrayOf("sh", "-c", shellCmd))
            ?: return null to "ERR:Shizuku.newProcess unavailable"

        return runCatching {
            val reader = BufferedReader(InputStreamReader(proc.inputStream))
            val firstLine = reader.readLine()
            if (firstLine == null) {
                val err = proc.errorStream.bufferedReader().readText().trim()
                proc.destroy()
                return@runCatching null to "ERR:app_process exited ($err)"
            }
            if (!firstLine.startsWith("OK:")) {
                proc.destroy()
                return@runCatching null to firstLine
            }
            val out = DataOutputStream(BufferedOutputStream(proc.outputStream, 256))
            PipeSession(proc, out) to firstLine
        }.getOrElse { err ->
            runCatching { proc.destroy() }
            null to "ERR:${err.javaClass.simpleName}: ${err.message}"
        }
    }
}
