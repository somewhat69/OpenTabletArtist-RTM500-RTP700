package io.github.opentabletartist.android.input

import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.pow
import kotlin.math.sign

/**
 * Motion-based touch + Swipe Speed + Phone Glide inertia engine for linear touch strips (1..7),
 * ported from OpenTabletDriver / OpenTabletArtist WheelBindings.cs.
 *
 * When [enableMotionTouch] is false, finger movement yields 1 discrete step per zone transition
 * with no acceleration or coasting.
 *
 * When [enableMotionTouch] is true, fast swipes multiply scroll output via [motionTouchSpeed]
 * and releasing a brisk flick starts an exponential-decay coasting glide controlled by
 * [motionTouchGlide] (60 Hz tick steps via [stepCoast]).
 */
class MotionTouchEngine(
    private val stripSteps: Int = 7,
    private val timeSourceSeconds: () -> Double = { System.nanoTime() / 1_000_000_000.0 }
) {
    private val stepsPerTick: Double = 360.0 / stripSteps.coerceAtLeast(1)

    var enableMotionTouch: Boolean = true
        set(value) {
            if (field == value) return
            field = value
            if (!value) reset(clearAccumulators = true)
        }

    var motionTouchSpeed: Float = DEFAULT_MOTION_SPEED
    var motionTouchGlide: Float = DEFAULT_MOTION_GLIDE
    var stepThresholdDegrees: Double = stepsPerTick // 1 strip zone = 1 base step

    private data class MotionSample(val timeSec: Double, val deltaDeg: Double)

    private val motionSamples = ArrayDeque<MotionSample>()

    private var lastPosition: Int? = null
    private var touchDownTime: Double = Double.NEGATIVE_INFINITY
    private var sampleAnchorTime: Double = Double.NEGATIVE_INFINITY
    private var lastMoveTime: Double = Double.NEGATIVE_INFINITY
    private var lastMoveSign: Int = 0
    private var currentVelocityDegPerSec: Double = 0.0

    var isCoasting: Boolean = false
        private set
    private var coastVelocityDegPerSec: Double = 0.0
    private var lastCoastTickTime: Double = 0.0

    private var caughtCoastVelocity: Double = 0.0
    private var caughtCoastTime: Double = Double.NEGATIVE_INFINITY
    private var caughtCoastSign: Int = 0

    private var fractionalDeltaDeg: Double = 0.0

    /**
     * Feed a linear strip reading (`1..7` when finger is on strip, `null` on finger lift).
     * Returns signed integer scroll steps (`+` = slide down / higher index, `-` = slide up / lower index).
     */
    fun onTouchStripPosition(position: Int?): Int {
        if (position == null) {
            if (lastPosition == null) return 0
            lastPosition = null
            val liftTime = timeSourceSeconds()
            touchDownTime = Double.NEGATIVE_INFINITY
            if (!enableMotionTouch || !tryStartCoastFromLift(liftTime)) {
                reset(clearAccumulators = true)
            }
            return 0
        }

        val prev = lastPosition
        if (prev == null) {
            val now = timeSourceSeconds()
            if (enableMotionTouch && isCoasting) {
                caughtCoastVelocity = coastVelocityDegPerSec
                caughtCoastTime = now
                caughtCoastSign = signOf(coastVelocityDegPerSec)
                stopCoast(clearAccumulators = true)
            } else if (enableMotionTouch) {
                stopCoast(clearAccumulators = false)
            }
            touchDownTime = now
            lastPosition = position
            return 0
        }

        lastPosition = position
        val delta = position - prev
        if (delta == 0) return 0

        if (!enableMotionTouch) {
            return delta
        }

        val now = timeSourceSeconds()
        if (isCoasting) {
            stopCoast(clearAccumulators = false)
        }

        val rawDeg = delta * stepsPerTick
        val gain = recordMotionAndGetGain(rawDeg, now)
        val scaledDeg = rawDeg * gain
        return emitScaledSteps(scaledDeg)
    }

    /**
     * Advances Phone Glide momentum by one tick (~16ms). Call periodically while [isCoasting] is true.
     * Returns signed integer scroll steps emitted on this frame (may be 0 while sub-step accumulates).
     */
    fun stepCoast(): Int {
        if (!isCoasting || !enableMotionTouch) {
            stopCoast(clearAccumulators = false)
            return 0
        }

        val now = timeSourceSeconds()
        var dt = now - lastCoastTickTime
        if (dt <= 0.0) return 0
        if (dt > 0.08) dt = 0.08
        lastCoastTickTime = now

        val tau = frictionTauSeconds(motionTouchGlide.toDouble())
        val decay = exp(-dt / tau)
        val displacedDeg = coastVelocityDegPerSec * tau * (1.0 - decay)
        coastVelocityDegPerSec *= decay

        val emitted = emitScaledSteps(displacedDeg)

        if (abs(coastVelocityDegPerSec) < MIN_COAST_VELOCITY_DEG_PER_SEC) {
            stopCoast(clearAccumulators = true)
        }
        return emitted
    }

    fun reset(clearAccumulators: Boolean = true) {
        lastPosition = null
        clearSwipeWindow()
        caughtCoastVelocity = 0.0
        caughtCoastTime = Double.NEGATIVE_INFINITY
        caughtCoastSign = 0
        stopCoast(clearAccumulators)
    }

    private fun emitScaledSteps(scaledDeg: Double): Int {
        val stepSize = stepThresholdDegrees.coerceAtLeast(1.0)
        // Reset residual fractional accumulator if direction flipped
        if (fractionalDeltaDeg != 0.0 && signOf(scaledDeg) != 0 && signOf(scaledDeg) != signOf(fractionalDeltaDeg)) {
            fractionalDeltaDeg = 0.0
        }
        fractionalDeltaDeg += scaledDeg
        val wholeSteps = (fractionalDeltaDeg / stepSize).toInt()
        if (wholeSteps != 0) {
            fractionalDeltaDeg -= wholeSteps * stepSize
        }
        return wholeSteps
    }

    private fun recordMotionAndGetGain(deltaDeg: Double, now: Double): Double {
        val moveSign = signOf(deltaDeg)
        val directionReversed = lastMoveSign != 0 && moveSign != lastMoveSign
        val gap = when {
            lastMoveTime != Double.NEGATIVE_INFINITY -> now - lastMoveTime
            touchDownTime != Double.NEGATIVE_INFINITY -> now - touchDownTime
            else -> Double.POSITIVE_INFINITY
        }

        if (directionReversed) {
            motionSamples.clear()
            sampleAnchorTime = Double.NEGATIVE_INFINITY
            caughtCoastVelocity = 0.0
        }

        if (gap > 0.300 || (lastMoveSign == 0 && gap.isInfinite())) {
            motionSamples.clear()
            sampleAnchorTime = now
            currentVelocityDegPerSec = 0.0
            lastMoveTime = now
            lastMoveSign = moveSign
            return 1.0
        }

        if (lastMoveTime != Double.NEGATIVE_INFINITY && now - lastMoveTime > IDLE_RESET_GAP_SECONDS) {
            motionSamples.clear()
            sampleAnchorTime = lastMoveTime
        }

        if (motionSamples.isEmpty() && sampleAnchorTime == Double.NEGATIVE_INFINITY) {
            sampleAnchorTime = if (touchDownTime != Double.NEGATIVE_INFINITY && now > touchDownTime) {
                touchDownTime
            } else {
                now
            }
        }

        motionSamples.addLast(MotionSample(now, deltaDeg))
        val windowStart = now - VELOCITY_WINDOW_SECONDS
        while (motionSamples.size > 1 && motionSamples.first().timeSec < windowStart) {
            sampleAnchorTime = motionSamples.removeFirst().timeSec
        }

        var totalDeg = 0.0
        for (sample in motionSamples) {
            totalDeg += sample.deltaDeg
        }

        val span = maxOf(MIN_WINDOW_SPAN_SECONDS, now - sampleAnchorTime)
        val velocity = (totalDeg / span).coerceIn(-MAX_VELOCITY_DEG_PER_SEC, MAX_VELOCITY_DEG_PER_SEC)

        currentVelocityDegPerSec = velocity
        lastMoveTime = now
        lastMoveSign = moveSign

        return computeVelocityGain(abs(velocity), clampSpeed(motionTouchSpeed))
    }

    private fun tryStartCoastFromLift(now: Double): Boolean {
        val glide = clampGlide(motionTouchGlide.toDouble())
        if (glide <= 0.05 || lastMoveTime == Double.NEGATIVE_INFINITY) return false

        val releaseAge = (now - lastMoveTime).coerceAtLeast(0.0)
        val releaseVelocity = currentVelocityDegPerSec * exp(-releaseAge / RELEASE_DECAY_TAU_SECONDS)
        if (abs(releaseVelocity) < FLICK_THRESHOLD_DEG_PER_SEC) return false

        val speedFactor = clampSpeed(motionTouchSpeed)
        val launchGain = computeVelocityGain(abs(releaseVelocity), speedFactor)
        val glideLaunchBoost = 0.55 + 0.30 * minOf(glide, 2.5)
        var initialCoastVelocity = releaseVelocity * launchGain * glideLaunchBoost

        if (caughtCoastSign == signOf(releaseVelocity) &&
            caughtCoastTime != Double.NEGATIVE_INFINITY &&
            now - caughtCoastTime <= RAPID_FLICK_CARRY_WINDOW_SECONDS
        ) {
            val carried = caughtCoastVelocity * exp(-(now - caughtCoastTime) / frictionTauSeconds(glide))
            initialCoastVelocity += carried * RAPID_FLICK_CARRY_RATIO
        }

        val maxCoastVelocity = 12000.0 * maxOf(1.0, speedFactor / DEFAULT_MOTION_SPEED)
        initialCoastVelocity = initialCoastVelocity.coerceIn(-maxCoastVelocity, maxCoastVelocity)

        if (abs(initialCoastVelocity) < MIN_COAST_VELOCITY_DEG_PER_SEC) return false

        clearSwipeWindow()
        caughtCoastVelocity = 0.0

        coastVelocityDegPerSec = initialCoastVelocity
        lastCoastTickTime = now
        isCoasting = true
        return true
    }

    private fun clearSwipeWindow() {
        motionSamples.clear()
        sampleAnchorTime = Double.NEGATIVE_INFINITY
        lastMoveTime = Double.NEGATIVE_INFINITY
        lastMoveSign = 0
        currentVelocityDegPerSec = 0.0
    }

    private fun stopCoast(clearAccumulators: Boolean) {
        isCoasting = false
        coastVelocityDegPerSec = 0.0
        lastCoastTickTime = 0.0
        if (clearAccumulators) {
            fractionalDeltaDeg = 0.0
        }
    }

    private fun signOf(value: Double): Int = when {
        value > 0.0 -> 1
        value < 0.0 -> -1
        else -> 0
    }

    companion object {
        const val DEFAULT_MOTION_SPEED = 1.5f
        const val DEFAULT_MOTION_GLIDE = 1.5f
        const val MIN_MOTION_SPEED = 0.25f
        const val MAX_MOTION_SPEED = 5.0f
        const val MIN_MOTION_GLIDE = 0.0f
        const val MAX_MOTION_GLIDE = 4.0f

        const val COAST_TICK_INTERVAL_MS = 16L
        private const val VELOCITY_WINDOW_SECONDS = 0.110
        private const val MIN_WINDOW_SPAN_SECONDS = 0.035
        private const val IDLE_RESET_GAP_SECONDS = 0.180
        private const val RELEASE_DECAY_TAU_SECONDS = 0.075
        private const val SPEED_BASELINE_DEG_PER_SEC = 160.0
        private const val SPEED_REFERENCE_DEG_PER_SEC = 640.0
        private const val FLICK_THRESHOLD_DEG_PER_SEC = 240.0
        private const val MAX_VELOCITY_DEG_PER_SEC = 4500.0
        private const val MIN_COAST_VELOCITY_DEG_PER_SEC = 85.0
        private const val RAPID_FLICK_CARRY_WINDOW_SECONDS = 0.280
        private const val RAPID_FLICK_CARRY_RATIO = 0.65

        fun computeVelocityGain(speedDegPerSec: Double, speedFactor: Double): Double {
            if (speedDegPerSec <= SPEED_BASELINE_DEG_PER_SEC) return 1.0
            val normalized = (speedDegPerSec - SPEED_BASELINE_DEG_PER_SEC) / SPEED_REFERENCE_DEG_PER_SEC
            val gain = 1.0 + speedFactor * 0.95 * normalized.pow(0.85)
            val maxGain = 1.0 + speedFactor * 3.0
            return minOf(gain, maxGain)
        }

        fun frictionTauSeconds(glideSetting: Double): Double =
            0.10 + 0.26 * clampGlide(glideSetting)

        fun estimatedGlideSeconds(glideSetting: Double): Double {
            val g = clampGlide(glideSetting)
            if (g <= 0.05) return 0.0
            return frictionTauSeconds(g) * 2.4
        }

        fun clampSpeed(speed: Float): Double {
            if (!speed.isFinite() || speed <= 0f) return DEFAULT_MOTION_SPEED.toDouble()
            return speed.toDouble().coerceIn(MIN_MOTION_SPEED.toDouble(), MAX_MOTION_SPEED.toDouble())
        }

        fun clampGlide(glide: Double): Double {
            if (!glide.isFinite() || glide < 0.0) return DEFAULT_MOTION_GLIDE.toDouble()
            return glide.coerceIn(MIN_MOTION_GLIDE.toDouble(), MAX_MOTION_GLIDE.toDouble())
        }
    }
}
