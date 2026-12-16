package io.github.opentabletartist.android.input

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class PenDynamicsTest {

    @Test
    fun linearCurveIsIdentity() {
        for (i in 0..10) {
            val x = i / 10.0
            assertEquals(x, PressureCurveMath.apply(x, PressureCurveSettings.DEFAULT), 1e-6)
        }
    }

    @Test
    fun positiveSoftnessProducesLighterTouchAndCutCreatesDeadzone() {
        val light = PressureCurveSettings(softness = 0.5, cutBelowMin = true, inputMin = 0.1)
        assertEquals(0.0, PressureCurveMath.apply(0.05, light), 1e-6)
        val mid = PressureCurveMath.apply(0.5, light)
        assertTrue("Lighter curve at 0.5 should exceed 0.5, was $mid", mid > 0.5)
    }

    @Test
    fun processorResetsSmoothingOnLift() {
        val proc = PenDynamicsProcessor(
            PenDynamicsSettings(pressureSmoothing = 0.35, positionSmoothing = 0.20)
        )
        assertFalse(proc.isDrawing(0.0))
        val first = proc.processPressureSample(0.8)
        assertEquals(0.8, first, 1e-6)

        val second = proc.processPressureSample(0.2)
        assertTrue("Smoothed second sample should lag toward first", second > 0.25)

        // Lift pen
        assertEquals(0.0, proc.processPressureSample(0.0), 1e-6)
        // Fresh stroke starts crisp at 0.2
        assertEquals(0.2, proc.processPressureSample(0.2), 1e-6)
    }
}
