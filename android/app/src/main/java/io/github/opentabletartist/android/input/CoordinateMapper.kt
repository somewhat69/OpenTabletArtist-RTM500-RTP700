package io.github.opentabletartist.android.input

import kotlin.math.abs
import kotlin.math.roundToInt

/**
 * Defines a sub-rectangle of the physical tablet surface in normalized [0..1] bounds
 * plus helpers for millimeter conversion and screen aspect matching.
 */
data class ActiveAreaConfig(
    val leftFrac: Float = 0f,
    val topFrac: Float = 0f,
    val widthFrac: Float = 1f,
    val heightFrac: Float = 1f
) {
    fun sanitized(): ActiveAreaConfig {
        val w = widthFrac.coerceIn(MIN_FRAC, 1f)
        val h = heightFrac.coerceIn(MIN_FRAC, 1f)
        val l = leftFrac.coerceIn(0f, (1f - w).coerceAtLeast(0f))
        val t = topFrac.coerceIn(0f, (1f - h).coerceAtLeast(0f))
        return ActiveAreaConfig(l, t, w, h)
    }

    fun isFullSurface(): Boolean {
        val s = sanitized()
        return s.leftFrac < 0.002f && s.topFrac < 0.002f &&
            s.widthFrac > 0.998f && s.heightFrac > 0.998f
    }

    fun leftMm(tabletWidthMm: Float): Float = sanitized().leftFrac * tabletWidthMm
    fun topMm(tabletHeightMm: Float): Float = sanitized().topFrac * tabletHeightMm
    fun widthMm(tabletWidthMm: Float): Float = sanitized().widthFrac * tabletWidthMm
    fun heightMm(tabletHeightMm: Float): Float = sanitized().heightFrac * tabletHeightMm

    companion object {
        const val MIN_FRAC = 0.10f
        val FULL = ActiveAreaConfig(0f, 0f, 1f, 1f)

        fun fromMillimeters(
            leftMm: Float,
            topMm: Float,
            widthMm: Float,
            heightMm: Float,
            tabletWidthMm: Float,
            tabletHeightMm: Float
        ): ActiveAreaConfig {
            val tw = tabletWidthMm.coerceAtLeast(1f)
            val th = tabletHeightMm.coerceAtLeast(1f)
            return ActiveAreaConfig(
                leftFrac = leftMm / tw,
                topFrac = topMm / th,
                widthFrac = widthMm / tw,
                heightFrac = heightMm / th
            ).sanitized()
        }

        /**
         * Returns the largest centered sub-area on the tablet whose physical aspect matches
         * the screen orientation (accounting for 0°/90°/180°/270° tablet rotation).
         */
        fun matchScreenAspect(
            tabletWidthMm: Float,
            tabletHeightMm: Float,
            screenWidthPx: Int,
            screenHeightPx: Int,
            rotationDegrees: Int
        ): ActiveAreaConfig {
            val tw = tabletWidthMm.coerceAtLeast(1f)
            val th = tabletHeightMm.coerceAtLeast(1f)
            val sw = screenWidthPx.coerceAtLeast(1).toFloat()
            val sh = screenHeightPx.coerceAtLeast(1).toFloat()

            val rotated = rotationDegrees == 90 || rotationDegrees == 270
            // Effective target aspect ratio needed in raw (unrotated) tablet space:
            val targetRawAspect = if (rotated) sh / sw else sw / sh
            val tabletAspect = tw / th

            val wFrac: Float
            val hFrac: Float
            if (tabletAspect > targetRawAspect) {
                // Tablet is wider than needed -> narrow width, keep full height
                hFrac = 1f
                wFrac = ((th * targetRawAspect) / tw).coerceIn(MIN_FRAC, 1f)
            } else {
                // Tablet is taller than needed -> narrow height, keep full width
                wFrac = 1f
                hFrac = ((tw / targetRawAspect) / th).coerceIn(MIN_FRAC, 1f)
            }

            return ActiveAreaConfig(
                leftFrac = ((1f - wFrac) / 2f).coerceAtLeast(0f),
                topFrac = ((1f - hFrac) / 2f).coerceAtLeast(0f),
                widthFrac = wFrac,
                heightFrac = hFrac
            ).sanitized()
        }
    }
}

/**
 * Maps raw tablet coordinates + Custom Active Area + rotation + mapping mode (Absolute /
 * Proportional / Relative) into virtual /dev/uhid HID digitizer coordinates [0..tabletMaxX, 0..tabletMaxY].
 */
class CoordinateMapper(
    private val tabletMaxX: Int,
    private val tabletMaxY: Int,
    private val screenWidth: Int,
    private val screenHeight: Int
) {
    enum class Mode(val label: String) {
        ABSOLUTE("Absolute — Map Active Area to Screen"),
        PROPORTIONAL("Proportional — Auto-Crop Aspect"),
        RELATIVE("Relative — Trackpad Mode")
    }

    data class TabletPoint(val x: Int, val y: Int, val tiltX: Int, val tiltY: Int)

    private var lastRawX: Float? = null
    private var lastRawY: Float? = null
    private var relX: Float = tabletMaxX / 2f
    private var relY: Float = tabletMaxY / 2f

    fun resetRelativeAnchor() {
        lastRawX = null
        lastRawY = null
    }

    fun mapToVirtualTablet(
        rawX: Int,
        rawY: Int,
        tiltX: Int,
        tiltY: Int,
        inRange: Boolean,
        activeArea: ActiveAreaConfig,
        mode: Mode,
        sensitivity: Float,
        rotationDegrees: Int
    ): TabletPoint {
        val rot = normalizeRotation(rotationDegrees)
        val (rtX, rtY) = rotateTilt(tiltX, tiltY, rot)

        if (!inRange) {
            resetRelativeAnchor()
            val area = activeArea.sanitized()
            val nx = normalizeInArea(rawX, tabletMaxX, area.leftFrac, area.widthFrac)
            val ny = normalizeInArea(rawY, tabletMaxY, area.topFrac, area.heightFrac)
            val (rx, ry) = rotateNormalized(nx, ny, rot)
            return TabletPoint(
                x = (rx * tabletMaxX).roundToInt().coerceIn(0, tabletMaxX),
                y = (ry * tabletMaxY).roundToInt().coerceIn(0, tabletMaxY),
                tiltX = rtX,
                tiltY = rtY
            )
        }

        val area = activeArea.sanitized()
        val nx = normalizeInArea(rawX, tabletMaxX, area.leftFrac, area.widthFrac)
        val ny = normalizeInArea(rawY, tabletMaxY, area.topFrac, area.heightFrac)
        val (rx, ry) = rotateNormalized(nx, ny, rot)

        return when (mode) {
            Mode.ABSOLUTE -> TabletPoint(
                x = (rx * tabletMaxX).roundToInt().coerceIn(0, tabletMaxX),
                y = (ry * tabletMaxY).roundToInt().coerceIn(0, tabletMaxY),
                tiltX = rtX,
                tiltY = rtY
            )

            Mode.PROPORTIONAL -> {
                val swapped = rot == 90 || rot == 270
                val areaW = (area.widthFrac * tabletMaxX).coerceAtLeast(1f)
                val areaH = (area.heightFrac * tabletMaxY).coerceAtLeast(1f)
                val areaAspect = if (swapped) areaH / areaW else areaW / areaH
                val screenAspect = screenWidth.coerceAtLeast(1).toFloat() / screenHeight.coerceAtLeast(1).toFloat()

                val px: Float
                val py: Float
                if (abs(areaAspect - screenAspect) < 0.01f) {
                    px = rx
                    py = ry
                } else if (areaAspect > screenAspect) {
                    val scale = areaAspect / screenAspect
                    px = ((rx - 0.5f) * scale + 0.5f).coerceIn(0f, 1f)
                    py = ry
                } else {
                    val scale = screenAspect / areaAspect
                    px = rx
                    py = ((ry - 0.5f) * scale + 0.5f).coerceIn(0f, 1f)
                }

                TabletPoint(
                    x = (px * tabletMaxX).roundToInt().coerceIn(0, tabletMaxX),
                    y = (py * tabletMaxY).roundToInt().coerceIn(0, tabletMaxY),
                    tiltX = rtX,
                    tiltY = rtY
                )
            }

            Mode.RELATIVE -> {
                val scaledX = rx * tabletMaxX
                val scaledY = ry * tabletMaxY
                val prevX = lastRawX
                val prevY = lastRawY
                lastRawX = scaledX
                lastRawY = scaledY
                if (prevX != null && prevY != null) {
                    val sens = sensitivity.coerceIn(0.25f, 3.0f)
                    relX = (relX + (scaledX - prevX) * sens).coerceIn(0f, tabletMaxX.toFloat())
                    relY = (relY + (scaledY - prevY) * sens).coerceIn(0f, tabletMaxY.toFloat())
                }
                TabletPoint(
                    x = relX.roundToInt().coerceIn(0, tabletMaxX),
                    y = relY.roundToInt().coerceIn(0, tabletMaxY),
                    tiltX = rtX,
                    tiltY = rtY
                )
            }
        }
    }

    private fun normalizeInArea(raw: Int, maxVal: Int, offsetFrac: Float, spanFrac: Float): Float {
        val m = maxVal.coerceAtLeast(1).toFloat()
        val start = offsetFrac * m
        val span = (spanFrac * m).coerceAtLeast(1f)
        return ((raw.toFloat() - start) / span).coerceIn(0f, 1f)
    }

    private fun normalizeRotation(deg: Int): Int = when (deg) {
        90, 180, 270 -> deg
        else -> 0
    }

    private fun rotateNormalized(nx: Float, ny: Float, rot: Int): Pair<Float, Float> = when (rot) {
        180 -> (1f - nx).coerceIn(0f, 1f) to (1f - ny).coerceIn(0f, 1f)
        90 -> (1f - ny).coerceIn(0f, 1f) to nx.coerceIn(0f, 1f)
        270 -> ny.coerceIn(0f, 1f) to (1f - nx).coerceIn(0f, 1f)
        else -> nx.coerceIn(0f, 1f) to ny.coerceIn(0f, 1f)
    }

    private fun rotateTilt(tiltX: Int, tiltY: Int, rot: Int): Pair<Int, Int> = when (rot) {
        180 -> -tiltX to -tiltY
        90 -> -tiltY to tiltX
        270 -> tiltY to -tiltX
        else -> tiltX to tiltY
    }
}
