package io.github.opentabletartist.android.input

import kotlin.math.pow

/**
 * Extended pressure curve + perceptual EMA smoothing ported 1:1 from
 * OpenTabletArtist (Domain/PressureCurve.cs, PenSmoothing.cs, PenDynamicsProcessor.cs).
 */
data class PressureCurveSettings(
    val softness: Double = 0.0,       // -0.9..0.9 ; >0 = lighter (concave), <0 = heavier (convex)
    val inputMin: Double = 0.0,       // 0..0.95
    val inputMax: Double = 1.0,       // 0.05..1.0
    val outputMin: Double = 0.0,      // 0..1
    val outputMax: Double = 1.0,      // 0..1
    val cutBelowMin: Boolean = false  // true = Cut (deadzone 0), false = Clamp to outputMin
) {
    fun sanitized(): PressureCurveSettings {
        val s = softness.coerceIn(-MAX_SOFTNESS, MAX_SOFTNESS)
        val inMin = inputMin.coerceIn(0.0, 0.95)
        val inMax = inputMax.coerceIn((inMin + 0.02).coerceAtMost(1.0), 1.0)
        val outMin = outputMin.coerceIn(0.0, 1.0)
        val outMax = outputMax.coerceIn(outMin, 1.0)
        return PressureCurveSettings(s, inMin, inMax, outMin, outMax, cutBelowMin)
    }

    companion object {
        const val MAX_SOFTNESS = 0.9
        val DEFAULT = PressureCurveSettings()
    }
}

data class PenDynamicsSettings(
    val curve: PressureCurveSettings = PressureCurveSettings.DEFAULT,
    val pressureSmoothing: Double = 0.0, // 0..0.50
    val positionSmoothing: Double = 0.0, // 0..0.25
    val smoothAfterCurve: Boolean = true
) {
    companion object {
        const val MAX_PRESSURE_SMOOTHING = 0.50
        const val MAX_POSITION_SMOOTHING = 0.25
        val DEFAULT = PenDynamicsSettings()
    }
}

object PressureCurveMath {
    fun apply(x: Double, rawParams: PressureCurveSettings): Double {
        val p = rawParams.sanitized()
        if (p.cutBelowMin && x < p.inputMin) return 0.0

        val inputRange = p.inputMax - p.inputMin
        val xNorm = if (inputRange > 0.0) ((x - p.inputMin) / inputRange).coerceIn(0.0, 1.0) else 0.0

        val exponent = if (p.softness >= 0.0) 1.0 - p.softness else 1.0 / (1.0 + p.softness)
        val curved = xNorm.coerceAtLeast(0.0).pow(exponent)

        return (p.outputMin + curved * (p.outputMax - p.outputMin)).coerceIn(0.0, 1.0)
    }
}

object PenSmoothingMath {
    const val MAX_FACTOR = 0.99

    fun ema(current: Double, previous: Double?, factor: Double): Double {
        val clamped = factor.coerceIn(0.0, MAX_FACTOR)
        if (clamped <= 0.0 || previous == null) return current
        val alpha = 1.0 - clamped
        return previous + alpha * (current - previous)
    }

    fun factorFromAmount(amount: Double): Double {
        if (amount <= 0.0) return 0.0
        if (amount >= 1.0) return MAX_FACTOR
        return amount.pow(0.02 / amount).coerceAtMost(MAX_FACTOR)
    }
}

class PenDynamicsProcessor(
    var settings: PenDynamicsSettings = PenDynamicsSettings.DEFAULT
) {
    private var smoothedPressure: Double? = null
    private var smoothedX: Double? = null
    private var smoothedY: Double? = null

    fun reset() {
        smoothedPressure = null
        smoothedX = null
        smoothedY = null
    }

    fun isDrawing(normalized: Double): Boolean =
        normalized > 0.0 && PressureCurveMath.apply(normalized, settings.curve) > 0.0

    fun processPressureSample(normalized: Double): Double {
        if (!isDrawing(normalized)) {
            smoothedPressure = null
            return 0.0
        }
        val factor = PenSmoothingMath.factorFromAmount(
            settings.pressureSmoothing.coerceIn(0.0, PenDynamicsSettings.MAX_PRESSURE_SMOOTHING)
        )
        val result = if (settings.smoothAfterCurve) {
            val curved = PressureCurveMath.apply(normalized, settings.curve)
            val ema = PenSmoothingMath.ema(curved, smoothedPressure, factor)
            smoothedPressure = ema
            ema
        } else {
            val ema = PenSmoothingMath.ema(normalized, smoothedPressure, factor)
            smoothedPressure = ema
            PressureCurveMath.apply(ema, settings.curve)
        }
        return result.coerceIn(0.0, 1.0)
    }

    fun processPositionSample(x: Double, y: Double, drawing: Boolean): Pair<Double, Double> {
        if (!drawing || settings.positionSmoothing <= 0.0) {
            if (!drawing) {
                smoothedX = null
                smoothedY = null
            }
            return x to y
        }
        val factor = PenSmoothingMath.factorFromAmount(
            settings.positionSmoothing.coerceIn(0.0, PenDynamicsSettings.MAX_POSITION_SMOOTHING)
        )
        val sx = PenSmoothingMath.ema(x, smoothedX, factor)
        val sy = PenSmoothingMath.ema(y, smoothedY, factor)
        smoothedX = sx
        smoothedY = sy
        return sx to sy
    }
}
