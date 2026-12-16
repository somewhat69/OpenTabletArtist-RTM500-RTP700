package io.github.opentabletartist.android.backend

import io.github.opentabletartist.android.config.DeviceProfile
import io.github.opentabletartist.android.input.CoordinateMapper
import io.github.opentabletartist.android.model.TabletModel
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class UhidProtocolAndProfileTest {

    @Test
    fun buildsValidDescriptorAndMouseRightClickReport() {
        val desc = UhidProtocol.buildHidReportDescriptor(55880, 34920, 8191)
        assertTrue(desc.size > 100)

        val mouseRight = UhidProtocol.encodeMouseReport(
            buttonMask = UhidProtocol.MOUSE_BTN_RIGHT,
            dx = 0,
            dy = 0,
            wheelDelta = -2
        )
        assertEquals(5, mouseRight.size)
        assertEquals(UhidProtocol.REPORT_ID_MOUSE.toByte(), mouseRight[0])
        assertEquals(0x02.toByte(), mouseRight[1])
        assertEquals((-2).toByte(), mouseRight[4])
    }

    @Test
    fun profileJsonRoundTripsCustomAreaPressureCurveAndGlide() {
        val original = DeviceProfile(
            name = "Test RTM-500",
            modelSelector = TabletModel.Selector.RTM_500,
            pointerMode = CoordinateMapper.Mode.PROPORTIONAL,
            rotationDegrees = 180,
            invertKeyOrder = true,
            areaLeftFrac = 0.1f,
            areaTopFrac = 0.15f,
            areaWidthFrac = 0.7f,
            areaHeightFrac = 0.75f,
            pressureSoftness = 0.45f,
            pressureInputMin = 0.08f,
            pressureInputMax = 0.92f,
            pressureOutputMax = 0.95f,
            pressureCutBelowMin = true,
            pressureSmoothing = 0.25f,
            positionSmoothing = 0.12f,
            touchStripMode = DeviceProfile.TouchStripMode.VERTICAL_SCROLL_INVERTED,
            enableMotionTouch = true,
            motionTouchSpeed = 2.4f,
            motionTouchGlide = 3.1f,
            penB1Action = DeviceProfile.ActionPreset.EYEDROPPER.id,
            penB2Action = DeviceProfile.ActionPreset.MOUSE_RIGHT.id
        )

        val parsed = DeviceProfile.fromJson(original.toJson())
        assertEquals(original.name, parsed.name)
        assertEquals(original.modelSelector, parsed.modelSelector)
        assertEquals(original.pointerMode, parsed.pointerMode)
        assertEquals(original.rotationDegrees, parsed.rotationDegrees)
        assertEquals(original.invertKeyOrder, parsed.invertKeyOrder)
        assertEquals(original.areaLeftFrac, parsed.areaLeftFrac, 0.001f)
        assertEquals(original.areaWidthFrac, parsed.areaWidthFrac, 0.001f)
        assertEquals(original.pressureSoftness, parsed.pressureSoftness, 0.001f)
        assertEquals(original.pressureCutBelowMin, parsed.pressureCutBelowMin)
        assertEquals(original.motionTouchSpeed, parsed.motionTouchSpeed, 0.001f)
        assertEquals(original.motionTouchGlide, parsed.motionTouchGlide, 0.001f)
        assertEquals(original.penB2Action, parsed.penB2Action)
    }
}
