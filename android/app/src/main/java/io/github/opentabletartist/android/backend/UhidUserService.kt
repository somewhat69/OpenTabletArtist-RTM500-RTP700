package io.github.opentabletartist.android.backend

import android.os.Process
import java.io.RandomAccessFile

/**
 * Runs inside Shizuku's privileged shell process (uid=2000).
 * Supports two backends:
 * 1. /dev/uhid (native kernel HID stylus+mouse+keyboard, works on AOSP/Samsung uid=2000 group uhid)
 * 2. InputManager / InputManagerGlobal injectInputEvent fallback (works on Xiaomi HyperOS Android 15/16
 *    when /dev/uhid is blocked by SELinux, provided "USB debugging (Security settings)" is enabled).
 */
class UhidUserService : IUhidService.Stub() {

    private enum class ActiveMode {
        NONE,
        UHID,
        INJECT_EVENTS
    }

    private val writeLock = Any()

    @Volatile
    private var activeMode: ActiveMode = ActiveMode.NONE

    @Volatile
    private var uhidFile: RandomAccessFile? = null

    @Volatile
    private var drainThread: Thread? = null

    @Volatile
    private var injector: AndroidInputInjector? = null

    @Volatile
    private var backendInfo: String = "Stopped"

    override fun startVirtualDevice(
        maxX: Int,
        maxY: Int,
        maxPressure: Int,
        screenWidth: Int,
        screenHeight: Int,
        backendPreference: Int
    ): String {
        destroyDevice()

        val uid = Process.myUid()
        var uhidError: String? = null

        if (backendPreference != PREF_INJECT_ONLY) {
            val uhidAttempt = runCatching {
                val raf = RandomAccessFile("/dev/uhid", "rw")
                val descriptor = UhidProtocol.buildHidReportDescriptor(maxX, maxY, maxPressure)
                val createEv = UhidProtocol.buildCreate2Event(
                    name = "OpenTabletArtist RTM500/RTP700",
                    vendorId = 0x256C,
                    productId = 0x0064,
                    reportDescriptor = descriptor
                )
                synchronized(writeLock) {
                    raf.write(createEv)
                }
                uhidFile = raf
                activeMode = ActiveMode.UHID
                startEventDrainThread(raf)
                backendInfo = "/dev/uhid (uid=$uid)"
                "OK:UHID:/dev/uhid active (uid=$uid)"
            }
            if (uhidAttempt.isSuccess) {
                return uhidAttempt.getOrThrow()
            }
            uhidError = uhidAttempt.exceptionOrNull()?.let {
                "${it.javaClass.simpleName}: ${it.message}"
            } ?: "Unknown /dev/uhid error"
            destroyDevice()
        }

        if (backendPreference != PREF_UHID_ONLY) {
            val inj = AndroidInputInjector(maxX, maxY, maxPressure, screenWidth, screenHeight)
            val injectErr = inj.probeAvailability()
            if (injectErr == null) {
                injector = inj
                activeMode = ActiveMode.INJECT_EVENTS
                backendInfo = if (uhidError != null) {
                    "Shizuku InputManager fallback (uid=$uid; /dev/uhid: $uhidError)"
                } else {
                    "Shizuku InputManager (uid=$uid)"
                }
                return "OK:INJECT:$backendInfo"
            }
            val msg = buildString {
                append("ERR:")
                if (uhidError != null) {
                    append("/dev/uhid [$uhidError] | ")
                }
                append("InputManager [$injectErr] (uid=$uid)")
                if (injectErr.contains("INJECT_EVENTS", ignoreCase = true) ||
                    injectErr.contains("permission", ignoreCase = true) ||
                    (uhidError?.contains("Permission denied", ignoreCase = true) == true)
                ) {
                    append(" — On Poco/Xiaomi HyperOS: enable Developer Options -> 'USB debugging (Security settings)' & reboot.")
                }
            }
            backendInfo = msg
            return msg
        }

        val errMsg = "ERR:/dev/uhid [$uhidError] (uid=$uid)"
        backendInfo = errMsg
        return errMsg
    }

    private fun startEventDrainThread(raf: RandomAccessFile) {
        val thread = Thread({
            val buf = ByteArray(UhidProtocol.UHID_EVENT_SIZE)
            while (activeMode == ActiveMode.UHID) {
                val n = runCatching { raf.read(buf) }.getOrElse { -1 }
                if (n <= 0) break
            }
        }, "uhid-event-drain").apply {
            isDaemon = true
            start()
        }
        drainThread = thread
    }

    override fun sendStylusReport(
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
        when (activeMode) {
            ActiveMode.UHID -> {
                val raf = uhidFile ?: return
                val report = UhidProtocol.encodeStylusReport(
                    x, y, pressure, tiltX, tiltY, inRange, tipDown, btn1, btn2
                )
                writeEvent(raf, UhidProtocol.buildInput2Event(report))
            }
            ActiveMode.INJECT_EVENTS -> {
                synchronized(writeLock) {
                    injector?.sendStylus(x, y, pressure, tiltX, tiltY, inRange, tipDown, btn1, btn2)
                }
            }
            ActiveMode.NONE -> Unit
        }
    }

    override fun sendMouseReport(buttonMask: Int, dx: Int, dy: Int, wheelDelta: Int) {
        when (activeMode) {
            ActiveMode.UHID -> {
                val raf = uhidFile ?: return
                val report = UhidProtocol.encodeMouseReport(buttonMask, dx, dy, wheelDelta)
                writeEvent(raf, UhidProtocol.buildInput2Event(report))
            }
            ActiveMode.INJECT_EVENTS -> {
                synchronized(writeLock) {
                    injector?.sendMouse(buttonMask, wheelDelta)
                }
            }
            ActiveMode.NONE -> Unit
        }
    }

    override fun sendKeyboardReport(modifiers: Int, hidKeyCode: Int) {
        when (activeMode) {
            ActiveMode.UHID -> {
                val raf = uhidFile ?: return
                val report = UhidProtocol.encodeKeyboardReport(modifiers, hidKeyCode)
                writeEvent(raf, UhidProtocol.buildInput2Event(report))
            }
            ActiveMode.INJECT_EVENTS -> {
                synchronized(writeLock) {
                    injector?.sendKeyboard(modifiers, hidKeyCode)
                }
            }
            ActiveMode.NONE -> Unit
        }
    }

    private fun writeEvent(raf: RandomAccessFile, eventBytes: ByteArray) {
        synchronized(writeLock) {
            if (activeMode != ActiveMode.UHID) return
            runCatching { raf.write(eventBytes) }
        }
    }

    override fun destroyDevice() {
        val prevMode = activeMode
        activeMode = ActiveMode.NONE
        val raf = uhidFile
        uhidFile = null
        if (raf != null) {
            synchronized(writeLock) {
                runCatching { raf.write(UhidProtocol.buildDestroyEvent()) }
                runCatching { raf.close() }
            }
        }
        drainThread?.interrupt()
        drainThread = null
        if (prevMode == ActiveMode.INJECT_EVENTS) {
            synchronized(writeLock) {
                injector?.reset()
            }
        }
        injector = null
    }

    override fun isDeviceActive(): Boolean = activeMode != ActiveMode.NONE

    override fun getBackendInfo(): String = backendInfo

    override fun runKernelDiagnostics(): String = buildString {
        appendLine("=== Shizuku Shell Environment ===")
        appendLine("uid=${Process.myUid()} pid=${Process.myPid()}")
        appendLine(execShell("id"))

        appendLine("\n=== Kernel USB Devices (/sys/bus/usb/devices) ===")
        val usbRoot = java.io.File("/sys/bus/usb/devices")
        val entries = usbRoot.listFiles()?.sortedBy { it.name }.orEmpty()
        var foundUsb = false
        for (dir in entries) {
            val vidFile = java.io.File(dir, "idVendor")
            val pidFile = java.io.File(dir, "idProduct")
            if (!vidFile.exists() || !pidFile.exists()) continue
            foundUsb = true
            val vid = runCatching { vidFile.readText().trim() }.getOrDefault("?")
            val pid = runCatching { pidFile.readText().trim() }.getOrDefault("?")
            val prod = runCatching { java.io.File(dir, "product").readText().trim() }.getOrDefault("")
            val mfg = runCatching { java.io.File(dir, "manufacturer").readText().trim() }.getOrDefault("")
            val bus = runCatching { java.io.File(dir, "busnum").readText().trim() }.getOrDefault("?")
            val dev = runCatching { java.io.File(dir, "devnum").readText().trim() }.getOrDefault("?")
            val cls = runCatching { java.io.File(dir, "bDeviceClass").readText().trim() }.getOrDefault("?")
            appendLine("${dir.name} [bus $bus dev $dev] $vid:$pid class=$cls '$mfg $prod'".trim())
        }
        if (!foundUsb) {
            appendLine("(unreadable or none via sysfs; lsusb: ${execShell("lsusb")})")
        }

        appendLine("\n=== /dev Nodes ===")
        appendLine(execShell("ls -l /dev/uhid /dev/uinput /dev/hidraw* /dev/bus/usb/*/* 2>&1"))

        appendLine("\n=== Kernel Input Devices (/proc/bus/input/devices) ===")
        val inputProc = runCatching {
            java.io.File("/proc/bus/input/devices").readLines()
                .filter { line ->
                    line.startsWith("I:") || line.startsWith("N:") ||
                        line.startsWith("P:") || line.startsWith("H:")
                }
                .take(80)
                .joinToString("\n")
        }.getOrElse { "unreadable: ${it.message}" }
        appendLine(inputProc)

        appendLine("\n=== Probe /dev/uhid, /dev/hidraw*, /dev/bus/usb & INJECT_EVENTS ===")
        val uhidProbe = runCatching {
            java.io.RandomAccessFile("/dev/uhid", "rw").use { "OK (rw opened)" }
        }.getOrElse { "${it.javaClass.simpleName}: ${it.message}" }
        appendLine("/dev/uhid open: $uhidProbe")

        val hidrawFiles = java.io.File("/dev").listFiles { _, name -> name.startsWith("hidraw") }.orEmpty()
        for (hf in hidrawFiles) {
            val res = runCatching {
                java.io.RandomAccessFile(hf, "rw").use { "OK (rw)" }
            }.getOrElse { "${it.javaClass.simpleName}: ${it.message}" }
            appendLine("${hf.absolutePath} open: $res")
        }

        val inj = AndroidInputInjector(1000, 1000, 8191, 1080, 2400)
        val injErr = inj.probeAvailability()
        appendLine("INJECT_EVENTS: ${injErr ?: "OK"}")
    }

    private fun execShell(cmd: String): String {
        return runCatching {
            val proc = ProcessBuilder("sh", "-c", cmd)
                .redirectErrorStream(true)
                .start()
            val out = proc.inputStream.bufferedReader().readText().trim()
            proc.waitFor()
            out.ifBlank { "(empty)" }
        }.getOrElse { "${it.javaClass.simpleName}: ${it.message}" }
    }

    companion object {
        const val PREF_AUTO = 0
        const val PREF_UHID_ONLY = 1
        const val PREF_INJECT_ONLY = 2
    }
}
