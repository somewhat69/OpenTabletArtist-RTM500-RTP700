package io.github.opentabletartist.android.protocol

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ReportDecoderTest {

    private val decoder = ReportDecoder()

    @Test
    fun decodesRtm500PenInRangeAndIgnoresVendorBytes8and9() {
        // Report 0x08, status 0x85 (InRange + Tip + B2), X=1000, Y=2000, P=4096, vendor 0x4C 0xCB, tilt=(-10, +15)
        val raw = byteArrayOf(
            0x08, 0x85.toByte(),
            0xE8.toByte(), 0x03, // X = 1000
            0xD0.toByte(), 0x07, // Y = 2000
            0x00, 0x10,          // P = 4096
            0x4C, 0xCB.toByte(), // vendor bytes ignored in 16-bit mode
            (-10).toByte(), 15
        )
        val decoded = decoder.decode(raw) as ReportDecoder.DecodedReport.Pen
        assertTrue(decoded.report.inRange)
        assertTrue(decoded.report.tipDown)
        assertFalse(decoded.report.button1)
        assertTrue(decoded.report.button2)
        assertEquals(1000, decoded.report.x)
        assertEquals(2000, decoded.report.y)
        assertEquals(4096, decoded.report.pressure)
        assertEquals(-10, decoded.report.tiltX)
        assertEquals(15, decoded.report.tiltY)
    }

    @Test
    fun decodesTouchStripZonesAndLift() {
        val zone4 = byteArrayOf(0x08, 0xF0.toByte(), 0x01, 0x01, 0x00, 0x04, 0x00, 0x00, 0, 0, 0, 0)
        val lift = byteArrayOf(0x08, 0xF0.toByte(), 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0, 0, 0, 0)

        val d4 = decoder.decode(zone4) as ReportDecoder.DecodedReport.Auxiliary
        val dLift = decoder.decode(lift) as ReportDecoder.DecodedReport.Auxiliary

        assertEquals(4, d4.report.touchStripPosition)
        assertNull(dLift.report.touchStripPosition)
    }

    @Test
    fun decodesPadKeyMask() {
        val raw = byteArrayOf(0x08, 0xE0.toByte(), 0x01, 0x01, 0x20, 0x00, 0, 0, 0, 0, 0, 0)
        val decoded = decoder.decode(raw) as ReportDecoder.DecodedReport.Auxiliary
        assertEquals(0x0020, decoded.report.pressedKeyMask)
    }
}
