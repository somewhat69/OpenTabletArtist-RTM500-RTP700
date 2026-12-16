package io.github.opentabletartist.android.ui

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.util.AttributeSet
import android.view.MotionEvent
import android.view.View
import io.github.opentabletartist.android.input.ActiveAreaConfig

/**
 * Interactive preview of the Huion RTM-500 / RTP-700 physical drawing surface,
 * showing K1-K4 / K1-K6 buttons on the left (or right at 180°) and allowing direct
 * touch-dragging of the custom Active Area box.
 */
class ActiveAreaPreviewView @JvmOverloads constructor(
    context: Context,
    attrs: AttributeSet? = null
) : View(context, attrs) {

    var tabletWidthMm: Float = 279.4f
        set(value) {
            field = value.coerceAtLeast(10f)
            invalidate()
        }

    var tabletHeightMm: Float = 174.6f
        set(value) {
            field = value.coerceAtLeast(10f)
            invalidate()
        }

    var keyCount: Int = 6
        set(value) {
            field = value.coerceIn(1, 10)
            invalidate()
        }

    var rotationDegrees: Int = 0
        set(value) {
            field = value
            invalidate()
        }

    var activeArea: ActiveAreaConfig = ActiveAreaConfig.FULL
        set(value) {
            field = value.sanitized()
            invalidate()
        }

    var onAreaDragged: ((ActiveAreaConfig) -> Unit)? = null

    private val tabletPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFF221A2B.toInt()
        style = Paint.Style.FILL
    }
    private val borderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFF5A4370.toInt()
        style = Paint.Style.STROKE
        strokeWidth = 3f
    }
    private val keyPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFF3A2B49.toInt()
        style = Paint.Style.FILL
    }
    private val areaFillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0x44EC4899.toInt()
        style = Paint.Style.FILL
    }
    private val areaStrokePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFFEC4899.toInt()
        style = Paint.Style.STROKE
        strokeWidth = 4f
    }
    private val labelPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFFF8F5FA.toInt()
        textSize = 30f
        textAlign = Paint.Align.CENTER
    }

    private val surfaceRect = RectF()
    private val areaRect = RectF()
    private var dragging = false
    private var dragLastX = 0f
    private var dragLastY = 0f

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val pad = 16f
        val availW = (width - pad * 2f).coerceAtLeast(40f)
        val availH = (height - pad * 2f).coerceAtLeast(40f)

        val tabletAspect = tabletWidthMm / tabletHeightMm
        val boxW: Float
        val boxH: Float
        if (availW / availH > tabletAspect) {
            boxH = availH
            boxW = boxH * tabletAspect
        } else {
            boxW = availW
            boxH = boxW / tabletAspect
        }

        val left = (width - boxW) / 2f
        val top = (height - boxH) / 2f
        val bodyRect = RectF(left, top, left + boxW, top + boxH)
        canvas.drawRoundRect(bodyRect, 18f, 18f, tabletPaint)
        canvas.drawRoundRect(bodyRect, 18f, 18f, borderPaint)

        // Draw key strip margin + active surface area
        val keyStripW = boxW * 0.10f
        val keysOnRight = rotationDegrees == 180
        if (keysOnRight) {
            surfaceRect.set(left + 12f, top + 12f, left + boxW - keyStripW - 8f, top + boxH - 12f)
        } else {
            surfaceRect.set(left + keyStripW + 8f, top + 12f, left + boxW - 12f, top + boxH - 12f)
        }

        val keyX = if (keysOnRight) left + boxW - keyStripW + 2f else left + 6f
        val keyW = (keyStripW - 8f).coerceAtLeast(6f)
        val slots = keyCount.coerceAtLeast(1)
        val slotH = (boxH - 28f) / slots
        for (i in 0 until slots) {
            val ky = top + 14f + i * slotH + 3f
            canvas.drawRoundRect(
                RectF(keyX, ky, keyX + keyW, ky + (slotH - 6f).coerceAtLeast(4f)),
                6f,
                6f,
                keyPaint
            )
        }

        canvas.drawRect(surfaceRect, borderPaint)

        val a = activeArea.sanitized()
        val ax = surfaceRect.left + a.leftFrac * surfaceRect.width()
        val ay = surfaceRect.top + a.topFrac * surfaceRect.height()
        val aw = a.widthFrac * surfaceRect.width()
        val ah = a.heightFrac * surfaceRect.height()
        areaRect.set(ax, ay, ax + aw, ay + ah)

        canvas.drawRect(areaRect, areaFillPaint)
        canvas.drawRect(areaRect, areaStrokePaint)

        val wMm = a.widthMm(tabletWidthMm)
        val hMm = a.heightMm(tabletHeightMm)
        val text = "%.1f × %.1f mm".format(wMm, hMm)
        canvas.drawText(text, areaRect.centerX(), areaRect.centerY() + 10f, labelPaint)
    }

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (surfaceRect.width() <= 1f || surfaceRect.height() <= 1f) return false
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                if (areaRect.contains(event.x, event.y)) {
                    parent?.requestDisallowInterceptTouchEvent(true)
                    dragging = true
                    dragLastX = event.x
                    dragLastY = event.y
                    return true
                }
            }
            MotionEvent.ACTION_MOVE -> {
                if (dragging) {
                    val dxFrac = (event.x - dragLastX) / surfaceRect.width()
                    val dyFrac = (event.y - dragLastY) / surfaceRect.height()
                    dragLastX = event.x
                    dragLastY = event.y
                    val cur = activeArea.sanitized()
                    val updated = cur.copy(
                        leftFrac = (cur.leftFrac + dxFrac).coerceIn(0f, (1f - cur.widthFrac).coerceAtLeast(0f)),
                        topFrac = (cur.topFrac + dyFrac).coerceIn(0f, (1f - cur.heightFrac).coerceAtLeast(0f))
                    ).sanitized()
                    activeArea = updated
                    onAreaDragged?.invoke(updated)
                    return true
                }
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                dragging = false
                parent?.requestDisallowInterceptTouchEvent(false)
            }
        }
        return super.onTouchEvent(event)
    }
}
