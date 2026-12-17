package io.github.opentabletartist.android.backend

import android.os.Looper
import java.io.BufferedInputStream
import java.io.DataInputStream

/**
 * Standalone entry point executed under Shizuku uid=2000 via `app_process`
 * (`Shizuku.newProcess`) so Android 16 devices affected by UserServiceStarter crashes
 * can still run /dev/uhid, InputManagerGlobal, and kernel probes reliably.
 */
object StandaloneDaemonMain {

    @JvmStatic
    fun main(args: Array<String>) {
        runCatching {
            if (Looper.myLooper() == null) {
                Looper.prepareMainLooper()
            }
        }

        val service = UhidUserService()
        val mode = args.firstOrNull() ?: "--probe"

        if (mode == "--probe") {
            println(service.runKernelDiagnostics())
            System.out.flush()
            return
        }

        if (mode == "--serve" && args.size >= 7) {
            val maxX = args[1].toIntOrNull() ?: 55880
            val maxY = args[2].toIntOrNull() ?: 34920
            val maxPressure = args[3].toIntOrNull() ?: 8191
            val screenW = args[4].toIntOrNull() ?: 1080
            val screenH = args[5].toIntOrNull() ?: 2400
            val pref = args[6].toIntOrNull() ?: UhidUserService.PREF_AUTO

            val result = service.startVirtualDevice(maxX, maxY, maxPressure, screenW, screenH, pref)
            println(result)
            System.out.flush()

            if (!result.startsWith("OK:")) {
                service.destroyDevice()
                return
            }

            try {
                val input = DataInputStream(BufferedInputStream(System.`in`, 4096))
                while (true) {
                    val pkt = PipeBridgeProtocol.readNext(input) ?: break
                    when (pkt) {
                        is PipeBridgeProtocol.Packet.Stylus -> {
                            val s = pkt.cmd
                            service.sendStylusReport(
                                s.x, s.y, s.pressure, s.tiltX, s.tiltY,
                                s.inRange, s.tipDown, s.btn1, s.btn2
                            )
                        }
                        is PipeBridgeProtocol.Packet.Mouse ->
                            service.sendMouseReport(pkt.buttonMask, pkt.dx, pkt.dy, pkt.wheelDelta)
                        is PipeBridgeProtocol.Packet.Keyboard ->
                            service.sendKeyboardReport(pkt.modifiers, pkt.hidKeyCode)
                        PipeBridgeProtocol.Packet.Quit -> break
                    }
                }
            } finally {
                service.destroyDevice()
            }
        } else {
            println("ERR:Invalid StandaloneDaemonMain args")
            System.out.flush()
        }
    }
}
