package io.github.opentabletartist.android.backend

import android.content.ComponentName
import android.content.ServiceConnection
import android.content.pm.PackageManager
import android.os.IBinder
import io.github.opentabletartist.android.BuildConfig
import rikka.shizuku.Shizuku

/**
 * Client-side manager binding to UhidUserService over Shizuku IPC.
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
            if (service != null && service.pingBinder()) {
                uhidService = IUhidService.Stub.asInterface(service)
                bound = true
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

    fun isConnected(): Boolean = bound && uhidService != null

    fun bind(callback: (Boolean, String) -> Unit) {
        onStateChanged = callback
        if (!hasShizukuPermission()) {
            callback(false, "Shizuku permission not granted.")
            return
        }
        if (isConnected()) {
            callback(true, "Shizuku service already connected.")
            return
        }
        runCatching {
            Shizuku.bindUserService(userServiceArgs, serviceConnection)
        }.onFailure { err ->
            callback(false, "Failed to bind Shizuku UserService: ${err.message}")
        }
    }

    fun rebind(callback: (Boolean, String) -> Unit) {
        uhidService = null
        bound = false
        bind(callback)
    }

    fun startVirtualDevice(
        maxX: Int,
        maxY: Int,
        maxPressure: Int,
        screenWidth: Int,
        screenHeight: Int,
        backendPreference: Int = UhidUserService.PREF_AUTO
    ): StartResult {
        val svc = uhidService ?: return StartResult(false, "Disconnected", "Shizuku UserService is null.")
        return runCatching {
            val raw = svc.startVirtualDevice(maxX, maxY, maxPressure, screenWidth, screenHeight, backendPreference)
                ?: "ERR:Null response from UserService"
            when {
                raw.startsWith("OK:UHID:") -> StartResult(true, "/dev/uhid", raw.removePrefix("OK:UHID:"))
                raw.startsWith("OK:INJECT:") -> StartResult(true, "Shizuku InputManager", raw.removePrefix("OK:INJECT:"))
                raw.startsWith("ERR:") -> StartResult(false, "Blocked", raw.removePrefix("ERR:"))
                else -> StartResult(false, "Error", raw)
            }
        }.getOrElse { err ->
            StartResult(false, "IPC Error", "${err.javaClass.simpleName}: ${err.message}")
        }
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
        runCatching {
            uhidService?.sendStylusReport(x, y, pressure, tiltX, tiltY, inRange, tipDown, btn1, btn2)
        }
    }

    fun sendMouse(buttonMask: Int, dx: Int = 0, dy: Int = 0, wheelDelta: Int = 0) {
        runCatching { uhidService?.sendMouseReport(buttonMask, dx, dy, wheelDelta) }
    }

    fun sendKey(modifiers: Int, hidKeyCode: Int) {
        runCatching { uhidService?.sendKeyboardReport(modifiers, hidKeyCode) }
    }

    fun runKernelDiagnostics(): String {
        val svc = uhidService ?: return "Shizuku service not bound yet."
        return runCatching { svc.runKernelDiagnostics() ?: "Empty response" }
            .getOrElse { "IPC failed: ${it.javaClass.simpleName}: ${it.message}" }
    }

    fun unbind() {
        runCatching { uhidService?.destroyDevice() }
        if (bound) {
            runCatching { Shizuku.unbindUserService(userServiceArgs, serviceConnection, true) }
        }
        uhidService = null
        bound = false
    }

    companion object {
        const val REQUEST_CODE_SHIZUKU = 5007
    }
}
