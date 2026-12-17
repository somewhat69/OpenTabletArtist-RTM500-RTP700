package io.github.opentabletartist.android.backend

import android.content.ComponentName
import android.content.ServiceConnection
import android.content.pm.PackageManager
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import io.github.opentabletartist.android.BuildConfig
import rikka.shizuku.Shizuku

/**
 * Client-side manager connecting to UhidUserService via Shizuku IPC,
 * automatically falling back to `Shizuku.newProcess` + StandaloneDaemonMain pipe bridge
 * when Android 16's UserServiceStarter fails/times out.
 */
class ShizukuUhidBackend {

    data class StartResult(
        val success: Boolean,
        val modeLabel: String,
        val detail: String
    )

    @Volatile
    private var uhidService: IUhidService? = null

    @Volatile
    private var bound: Boolean = false

    @Volatile
    private var pipeSession: ShizukuProcessFallback.PipeSession? = null

    @Volatile
    private var usePipeFallback: Boolean = false

    private val mainHandler = Handler(Looper.getMainLooper())
    private var bindTimeoutRunnable: Runnable? = null
    private var cachedApkPath: String = ""
    private var onStateChanged: ((Boolean, String) -> Unit)? = null

    private val userServiceArgs = Shizuku.UserServiceArgs(
        ComponentName(BuildConfig.APPLICATION_ID, UhidUserService::class.java.name)
    )
        .daemon(false)
        .processNameSuffix("uhid")
        .debuggable(BuildConfig.DEBUG)
        .version(BuildConfig.VERSION_CODE)

    private val serviceConnection = object : ServiceConnection {
        override fun onServiceConnected(name: ComponentName?, service: IBinder?) {
            cancelBindTimeout()
            if (service != null && service.pingBinder()) {
                uhidService = IUhidService.Stub.asInterface(service)
                bound = true
                usePipeFallback = false
                onStateChanged?.invoke(true, "Shizuku service connected")
            }
        }

        override fun onServiceDisconnected(name: ComponentName?) {
            uhidService = null
            bound = false
            onStateChanged?.invoke(false, "Shizuku service disconnected")
        }
    }

    fun isShizukuRunning(): Boolean = runCatching { Shizuku.pingBinder() }.getOrDefault(false)

    fun hasShizukuPermission(): Boolean {
        if (!isShizukuRunning()) return false
        return runCatching {
            Shizuku.checkSelfPermission() == PackageManager.PERMISSION_GRANTED
        }.getOrDefault(false)
    }

    fun requestShizukuPermission(requestCode: Int = REQUEST_CODE_SHIZUKU) {
        if (isShizukuRunning() && !hasShizukuPermission()) {
            Shizuku.requestPermission(requestCode)
        }
    }

    fun isConnected(): Boolean = (bound && uhidService != null) || pipeSession != null

    fun bind(
        apkPath: String = "",
        allowPipeFallback: Boolean = true,
        callback: (Boolean, String) -> Unit
    ) {
        if (apkPath.isNotBlank()) cachedApkPath = apkPath
        onStateChanged = callback
        if (!hasShizukuPermission()) {
            callback(false, "Shizuku permission not granted.")
            return
        }
        if (bound && uhidService != null) {
            callback(true, "Shizuku service already connected.")
            return
        }

        cancelBindTimeout()
        if (allowPipeFallback && cachedApkPath.isNotBlank()) {
            val timeout = Runnable {
                if (!bound && uhidService == null) {
                    usePipeFallback = true
                    callback(true, "Shizuku pipe fallback active (UserService bind timed out)")
                }
            }
            bindTimeoutRunnable = timeout
            mainHandler.postDelayed(timeout, USER_SERVICE_TIMEOUT_MS)
        }

        runCatching {
            Shizuku.bindUserService(userServiceArgs, serviceConnection)
        }.onFailure { err ->
            cancelBindTimeout()
            if (allowPipeFallback && cachedApkPath.isNotBlank()) {
                usePipeFallback = true
                callback(true, "Shizuku pipe fallback active (${err.message})")
            } else {
                callback(false, "Failed to bind Shizuku UserService: ${err.message}")
            }
        }
    }

    fun rebind(apkPath: String = "", callback: (Boolean, String) -> Unit) {
        uhidService = null
        bound = false
        pipeSession?.close()
        pipeSession = null
        bind(apkPath, allowPipeFallback = true, callback = callback)
    }

    fun startVirtualDevice(
        maxX: Int,
        maxY: Int,
        maxPressure: Int,
        screenWidth: Int,
        screenHeight: Int,
        backendPreference: Int = UhidUserService.PREF_AUTO
    ): StartResult {
        val svc = uhidService
        if (svc != null && !usePipeFallback) {
            return parseStartResult(
                runCatching {
                    svc.startVirtualDevice(maxX, maxY, maxPressure, screenWidth, screenHeight, backendPreference)
                        ?: "ERR:Null response from UserService"
                }.getOrElse { err ->
                    "ERR:${err.javaClass.simpleName}: ${err.message}"
                }
            )
        }

        if (cachedApkPath.isBlank()) {
            return StartResult(false, "Disconnected", "Missing APK path for pipe fallback.")
        }

        pipeSession?.close()
        pipeSession = null
        val (session, raw) = ShizukuProcessFallback.startPipeBridge(
            cachedApkPath, maxX, maxY, maxPressure, screenWidth, screenHeight, backendPreference
        )
        pipeSession = session
        return parseStartResult(raw)
    }

    private fun parseStartResult(raw: String): StartResult = when {
        raw.startsWith("OK:UHID:") -> StartResult(true, "/dev/uhid", raw.removePrefix("OK:UHID:"))
        raw.startsWith("OK:INJECT:") -> StartResult(true, "Shizuku InputManager", raw.removePrefix("OK:INJECT:"))
        raw.startsWith("ERR:") -> StartResult(false, "Blocked", raw.removePrefix("ERR:"))
        else -> StartResult(false, "Error", raw)
    }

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
        val svc = uhidService
        if (svc != null && !usePipeFallback) {
            runCatching {
                svc.sendStylusReport(x, y, pressure, tiltX, tiltY, inRange, tipDown, btn1, btn2)
            }
        } else {
            pipeSession?.sendStylus(x, y, pressure, tiltX, tiltY, inRange, tipDown, btn1, btn2)
        }
    }

    fun sendMouse(buttonMask: Int, dx: Int = 0, dy: Int = 0, wheelDelta: Int = 0) {
        val svc = uhidService
        if (svc != null && !usePipeFallback) {
            runCatching { svc.sendMouseReport(buttonMask, dx, dy, wheelDelta) }
        } else {
            pipeSession?.sendMouse(buttonMask, dx, dy, wheelDelta)
        }
    }

    fun sendKey(modifiers: Int, hidKeyCode: Int) {
        val svc = uhidService
        if (svc != null && !usePipeFallback) {
            runCatching { svc.sendKeyboardReport(modifiers, hidKeyCode) }
        } else {
            pipeSession?.sendKey(modifiers, hidKeyCode)
        }
    }

    fun runKernelDiagnostics(): String {
        val svc = uhidService ?: return "Shizuku UserService not bound."
        return runCatching { svc.runKernelDiagnostics() ?: "Empty response" }
            .getOrElse { "IPC failed: ${it.javaClass.simpleName}: ${it.message}" }
    }

    fun unbind() {
        cancelBindTimeout()
        pipeSession?.close()
        pipeSession = null
        usePipeFallback = false
        runCatching { uhidService?.destroyDevice() }
        if (bound) {
            runCatching { Shizuku.unbindUserService(userServiceArgs, serviceConnection, true) }
        }
        uhidService = null
        bound = false
    }

    private fun cancelBindTimeout() {
        bindTimeoutRunnable?.let { mainHandler.removeCallbacks(it) }
        bindTimeoutRunnable = null
    }

    companion object {
        const val REQUEST_CODE_SHIZUKU = 5007
        private const val USER_SERVICE_TIMEOUT_MS = 2500L
    }
}
