package io.github.opentabletartist.android.backend

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream

class PipeBridgeProtocolTest {

    @Test
    fun roundTripsStylusMouseKeyboardAndQuitFrames() {
        val baos = ByteArrayOutputStream()
        val out = DataOutputStream(baos)

        val stylus = PipeBridgeProtocol.StylusCmd(
            x = 12345,
            y = 23456,
            pressure = 4096,
            tiltX = -25,
            tiltY = 30,
            inRange = true,
            tipDown = false,
            btn1 = true,
            btn2 = false
        )
        PipeBridgeProtocol.writeStylus(out, stylus)
        PipeBridgeProtocol.writeMouse(out, UhidProtocol.MOUSE_BTN_RIGHT, 0, 0, -3)
        PipeBridgeProtocol.writeKeyboard(out, 0x01, 0x1D)
        PipeBridgeProtocol.writeQuit(out)
        out.close()

        val input = DataInputStream(ByteArrayInputStream(baos.toByteArray()))
        assertEquals(PipeBridgeProtocol.Packet.Stylus(stylus), PipeBridgeProtocol.readNext(input))
        assertEquals(
            PipeBridgeProtocol.Packet.Mouse(UhidProtocol.MOUSE_BTN_RIGHT, 0, 0, -3),
            PipeBridgeProtocol.readNext(input)
        )
        assertEquals(PipeBridgeProtocol.Packet.Keyboard(0x01, 0x1D), PipeBridgeProtocol.readNext(input))
        assertEquals(PipeBridgeProtocol.Packet.Quit, PipeBridgeProtocol.readNext(input))
        assertNull(PipeBridgeProtocol.readNext(input))
    }
}
