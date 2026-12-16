package io.github.opentabletartist.android.ui

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.util.AttributeSet
import android.view.View
import io.github.opentabletartist.android.input.PressureCurveMath
import io.github.opentabletartist.android.input.PressureCurveSettings

/**
 * Live preview chart of the Extended Pressure Curve (mirroring OpenTabletArtist's PressureCurveChart).
 */
class PressureCurvePreviewView @JvmOverloads constructor(
    context: Context,
    attrs: AttributeSet? = null
) : View(context, attrs) {

    var curveSettings: PressureCurveSettings = PressureCurveSettings.DEFAULT
        set(value) {
            field = value.sanitized()
            invalidate()
        }

    private val bgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFF221A2B.toInt()
        style = Paint.Style.FILL
    }
    private val gridPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFF3E304D.toInt()
        style = Paint.Style.STROKE
        strokeWidth = 2f
    }
    private val linearPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0x55B8ACC6.toInt()
        style = Paint.Style.STROKE
        strokeWidth = 2.5f
    }
    private val curvePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFFEC4899.toInt()
        style = Paint.Style.STROKE
        strokeWidth = 5f
    }
    private val curvePath = Path()

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val pad = 16f
        val left = pad
        val top = pad
        val right = (width - pad).coerceAtLeast(left + 10f)
        val bottom = (height - pad).coerceAtLeast(top + 10f)
        val w = right - left
        val h = bottom - top

        canvas.drawRoundRect(left, top, right, bottom, 14f, 14f, bgPaint)

        for (i in 1..3) {
            val f = i / 4f
            canvas.drawLine(left + w * f, top, left + w * f, bottom, gridPaint)
            canvas.drawLine(left, top + h * f, right, top + h * f, gridPaint)
        }
        canvas.drawLine(left, bottom, right, top, linearPaint)

        curvePath.reset()
        val steps = 64
        for (i in 0..steps) {
            val xNorm = i.toDouble() / steps
            val yNorm = PressureCurveMath.apply(xNorm, curveSettings).toFloat()
            val px = left + xNorm.toFloat() * w
            val py = bottom - yNorm * h
            if (i == 0) curvePath.moveTo(px, py) else curvePath.lineTo(px, py)
        }
        canvas.drawPath(curvePath, curvePaint)
    }
}
