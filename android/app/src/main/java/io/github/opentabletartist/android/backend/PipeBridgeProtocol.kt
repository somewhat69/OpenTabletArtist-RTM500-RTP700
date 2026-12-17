package io.github.opentabletartist.android.backend

import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.EOFException

/**
 * Compact binary framing protocol over ShizukuRemoteProcess stdin/stdout
 * between TabletService and StandaloneDaemonMain (app_process).
 */
object PipeBridgeProtocol {
    const val CMD_STYLUS: Byte = 1
    const val CMD_MOUSE: Byte = 2
    const val CMD_KEYBOARD: Byte = 3
    const val CMD_QUIT: Byte = 4

    data class StylusCmd(
        val x: Int,
        val y: Int,
        val pressure: Int,
        val tiltX: Int,
        val tiltY: Int,
        val inRange: Boolean,
        val tipDown: Boolean,
        val btn1: Boolean,
        val btn2: Boolean
    )

    sealed interface Packet {
        data class Stylus(val cmd: StylusCmd) : Packet
        data class Mouse(val buttonMask: Int, val dx: Int, val dy: Int, val wheelDelta: Int) : Packet
        data class Keyboard(val modifiers: Int, val hidKeyCode: Int) : Packet
        data object Quit : Packet
    }

    fun writeStylus(out: DataOutputStream, cmd: StylusCmd) {
        out.writeByte(CMD_STYLUS.toInt())
        out.writeInt(cmd.x)
        out.writeInt(cmd.y)
        out.writeInt(cmd.pressure)
        out.writeByte(cmd.tiltX)
        out.writeByte(cmd.tiltY)
        var flags = 0
        if (cmd.inRange) flags = flags or 0x01
        if (cmd.tipDown) flags = flags or 0x02
        if (cmd.btn1) flags = flags or 0x04
        if (cmd.btn2) flags = flags or 0x08
        out.writeByte(flags)
        out.flush()
    }

    fun writeMouse(out: DataOutputStream, buttonMask: Int, dx: Int, dy: Int, wheelDelta: Int) {
        out.writeByte(CMD_MOUSE.toInt())
        out.writeByte(buttonMask)
        out.writeByte(dx)
        out.writeByte(dy)
        out.writeByte(wheelDelta)
        out.flush()
    }

    fun writeKeyboard(out: DataOutputStream, modifiers: Int, hidKeyCode: Int) {
        out.writeByte(CMD_KEYBOARD.toInt())
        out.writeByte(modifiers)
        out.writeByte(hidKeyCode)
        out.flush()
    }

    fun writeQuit(out: DataOutputStream) {
        out.writeByte(CMD_QUIT.toInt())
        out.flush()
    }

    fun readNext(input: DataInputStream): Packet? {
        val cmd = try {
            input.readByte()
        } catch (_: EOFException) {
            return null
        }
        return when (cmd) {
            CMD_STYLUS -> {
                val x = input.readInt()
                val y = input.readInt()
                val pressure = input.readInt()
                val tiltX = input.readByte().toInt()
                val tiltY = input.readByte().toInt()
                val flags = input.readUnsignedByte()
                Packet.Stylus(
                    StylusCmd(
                        x = x,
                        y = y,
                        pressure = pressure,
                        tiltX = tiltX,
                        tiltY = tiltY,
                        inRange = (flags and 0x01) != 0,
                        tipDown = (flags and 0x02) != 0,
                        btn1 = (flags and 0x04) != 0,
                        btn2 = (flags and 0x08) != 0
                    )
                )
            }
            CMD_MOUSE -> {
                val mask = input.readUnsignedByte()
                val dx = input.readByte().toInt()
                val dy = input.readByte().toInt()
                val wheel = input.readByte().toInt()
                Packet.Mouse(mask, dx, dy, wheel)
            }
            CMD_KEYBOARD -> {
                val mods = input.readUnsignedByte()
                val key = input.readUnsignedByte()
                Packet.Keyboard(mods, key)
            }
            CMD_QUIT -> Packet.Quit
            else -> null
        }
    }
}
