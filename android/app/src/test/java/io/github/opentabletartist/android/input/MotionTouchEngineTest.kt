package io.github.opentabletartist.android.input

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class MotionTouchEngineTest {

    @Test
    fun discreteModeEmitsOneStepPerZoneWithoutCoasting() {
        var now = 0.0
        val engine = MotionTouchEngine(stripSteps = 7) { now }
        engine.enableMotionTouch = false

        assertEquals(0, engine.onTouchStripPosition(1))
        now += 0.02
        assertEquals(1, engine.onTouchStripPosition(2))
        now += 0.02
        assertEquals(1, engine.onTouchStripPosition(3))
        now += 0.02
        assertEquals(0, engine.onTouchStripPosition(null))
        assertFalse(engine.isCoasting)
    }

    @Test
    fun fastSwipeStartsPhoneGlideCoastAndDecays() {
        var now = 1.0
        val engine = MotionTouchEngine(stripSteps = 7) { now }
        engine.enableMotionTouch = true
        engine.motionTouchSpeed = 2.0f
        engine.motionTouchGlide = 2.0f

        assertEquals(0, engine.onTouchStripPosition(1))
        var total = 0
        for (pos in 2..7) {
            now += 0.015 // brisk finger swipe across 7-zone strip
            total += engine.onTouchStripPosition(pos)
        }
        assertTrue("Expected swipe ticks > 5, got $total", total > 5)

        now += 0.010
        engine.onTouchStripPosition(null)
        assertTrue("Expected Phone Glide to start coasting after brisk flick", engine.isCoasting)

        var coastTicks = 0
        var iterations = 0
        while (engine.isCoasting && iterations < 200) {
            now += 0.016
            coastTicks += engine.stepCoast()
            iterations++
        }
        assertTrue("Expected Phone Glide coast steps > 0", coastTicks > 0)
        assertFalse("Coast should eventually settle", engine.isCoasting)
    }

    @Test
    fun glideZeroDisablesCoasting() {
        var now = 1.0
        val engine = MotionTouchEngine(stripSteps = 7) { now }
        engine.enableMotionTouch = true
        engine.motionTouchGlide = 0f

        engine.onTouchStripPosition(1)
        now += 0.015
        engine.onTouchStripPosition(4)
        now += 0.015
        engine.onTouchStripPosition(7)
        now += 0.01
        engine.onTouchStripPosition(null)

        assertFalse(engine.isCoasting)
    }
}
