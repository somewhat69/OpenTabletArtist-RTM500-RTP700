package io.github.opentabletartist.android.backend

import android.annotation.SuppressLint
import android.hardware.input.InputManager
import android.os.Process
import android.os.SystemClock
import android.view.InputDevice
import android.view.InputEvent
import android.view.KeyCharacterMap
import android.view.KeyEvent
import android.view.MotionEvent
import java.lang.reflect.Method
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.sin

/**
 * Fallback Shizuku input backend using Android InputManagerGlobal / InputManager injectInputEvent().
 * Used when /dev/uhid is blocked by OEM SELinux policies (e.g. Xiaomi HyperOS Android 15/16).
 * Requires shell uid=2000 INJECT_EVENTS permission ("USB debugging (Security settings)" on Xiaomi/Poco).
 */
class AndroidInputInjector(
    private var maxX: Int,
    private var maxY: Int,
    private var maxPressure: Int,
    private var screenWidth: Int,
    private var screenHeight: Int
) {

    private var injectTarget: Any? = null
    private var injectMethod: Method? = null
    private var setActionButtonMethod: Method? = null

    private var lastInRange = false
    private var lastTipDown = false
    private var lastStylusButtons = 0
    private var lastMouseButtons = 0
    private var downTimeMs = 0L
    private var lastScreenX = 0f
    private var lastScreenY = 0f

    private var heldKeyStroke: HidKeyMapping.AndroidKeyStroke? = null
    private var keyDownTimeMs = 0L

    @Volatile
    var lastError: String = ""
        private set

    fun configure(maxX: Int, maxY: Int, maxPressure: Int, screenWidth: Int, screenHeight: Int) {
        this.maxX = maxX.coerceAtLeast(1)
        this.maxY = maxY.coerceAtLeast(1)
        this.maxPressure = maxPressure.coerceAtLeast(1)
        this.screenWidth = screenWidth.coerceAtLeast(1)
        this.screenHeight = screenHeight.coerceAtLeast(1)
        this.lastScreenX = this.screenWidth / 2f
        this.lastScreenY = this.screenHeight / 2f
    }

    /**
     * Probes whether InputManagerGlobal / InputManager is reachable AND INJECT_EVENTS succeeds.
     * Returns null on success or a descriptive diagnostic error string on failure.
     */
    @SuppressLint("PrivateApi")
    fun probeAvailability(): String? {
        val resolved = resolveInjectMethod() ?: return "InputManagerGlobal/InputManager reflect failed."
        injectTarget = resolved.first
        injectMethod = resolved.second
        setActionButtonMethod = runCatching {
            MotionEvent::class.java.getMethod("setActionButton", Int::class.javaPrimitiveType)
                .apply { isAccessible = true }
        }.getOrNull()

        // Test INJECT_EVENTS permission with a harmless key-up on KEYCODE_UNKNOWN
        val now = SystemClock.uptimeMillis()
        val testEvent = KeyEvent(
            now, now, KeyEvent.ACTION_UP, KeyEvent.KEYCODE_UNKNOWN,
            0, 0, KeyCharacterMap.VIRTUAL_KEYBOARD, 0, 0, InputDevice.SOURCE_KEYBOARD
        )
        return runCatching {
            val ok = invokeInject(testEvent)
            if (ok) {
                lastError = ""
                null
            } else {
                "injectInputEvent returned false."
            }
        }.getOrElse { err ->
            val cause = err.cause ?: err
            val msg = cause.message ?: cause.javaClass.simpleName
            lastError = msg
            msg
        }
    }

    fun sendStylus(
        x: Int,
        y: Int,
        pressure: Int,
        tiltX: Int,
        tiltY: Int,
        inRange: Boolean,
        tipDown: Boolean,
        btn1: Boolean,
        btn2: Boolean
    ) {
        val sx = (x.toFloat() / maxX) * screenWidth
        val sy = (y.toFloat() / maxY) * screenHeight
        lastScreenX = sx
        lastScreenY = sy

        val normP = if (tipDown && inRange) (pressure.toFloat() / maxPressure).coerceIn(0.01f, 1f) else 0f
        var buttons = 0
        if (inRange && btn1) buttons = buttons or MotionEvent.BUTTON_STYLUS_PRIMARY
        if (inRange && btn2) buttons = buttons or MotionEvent.BUTTON_STYLUS_SECONDARY

        val now = SystemClock.uptimeMillis()

        if (!inRange) {
            if (lastTipDown) {
                emitStylusMotion(MotionEvent.ACTION_UP, sx, sy, 0f, tiltX, tiltY, 0, now)
                lastTipDown = false
            }
            if (lastInRange) {
                emitStylusMotion(MotionEvent.ACTION_HOVER_EXIT, sx, sy, 0f, tiltX, tiltY, 0, now)
                lastInRange = false
            }
            lastStylusButtons = 0
            return
        }

        if (tipDown && !lastTipDown) {
            if (lastInRange) {
                emitStylusMotion(MotionEvent.ACTION_HOVER_EXIT, sx, sy, 0f, tiltX, tiltY, buttons, now)
            }
            downTimeMs = now
            emitStylusMotion(MotionEvent.ACTION_DOWN, sx, sy, normP, tiltX, tiltY, buttons, now)
            lastTipDown = true
            lastInRange = true
        } else if (tipDown && lastTipDown) {
            emitStylusMotion(MotionEvent.ACTION_MOVE, sx, sy, normP, tiltX, tiltY, buttons, now)
        } else if (!tipDown && lastTipDown) {
            emitStylusMotion(MotionEvent.ACTION_UP, sx, sy, 0f, tiltX, tiltY, buttons, now)
            lastTipDown = false
            emitStylusMotion(MotionEvent.ACTION_HOVER_ENTER, sx, sy, 0f, tiltX, tiltY, buttons, now)
            lastInRange = true
        } else {
            // Hovering
            val action = if (!lastInRange) MotionEvent.ACTION_HOVER_ENTER else MotionEvent.ACTION_HOVER_MOVE
            emitStylusMotion(action, sx, sy, 0f, tiltX, tiltY, buttons, now)
            lastInRange = true

            if (buttons != lastStylusButtons) {
                val changed = buttons xor lastStylusButtons
                val pressed = (buttons and changed) != 0
                val pressAction = if (pressed) MotionEvent.ACTION_BUTTON_PRESS else MotionEvent.ACTION_BUTTON_RELEASE
                emitStylusMotion(pressAction, sx, sy, 0f, tiltX, tiltY, buttons, now, actionButton = changed)
            }
        }
        lastStylusButtons = buttons
    }

    fun sendMouse(buttonMask: Int, wheelDelta: Int) {
        val now = SystemClock.uptimeMillis()
        var androidMouseButtons = 0
        if ((buttonMask and UhidProtocol.MOUSE_BTN_LEFT) != 0) androidMouseButtons = androidMouseButtons or MotionEvent.BUTTON_PRIMARY
        if ((buttonMask and UhidProtocol.MOUSE_BTN_RIGHT) != 0) androidMouseButtons = androidMouseButtons or MotionEvent.BUTTON_SECONDARY
        if ((buttonMask and UhidProtocol.MOUSE_BTN_MIDDLE) != 0) androidMouseButtons = androidMouseButtons or MotionEvent.BUTTON_TERTIARY

        if (androidMouseButtons != lastMouseButtons) {
            val changed = androidMouseButtons xor lastMouseButtons
            val pressed = (androidMouseButtons and changed) != 0
            if (pressed && lastMouseButtons == 0) {
                downTimeMs = now
                emitMouseMotion(MotionEvent.ACTION_DOWN, lastScreenX, lastScreenY, androidMouseButtons, 0f, now)
                emitMouseMotion(MotionEvent.ACTION_BUTTON_PRESS, lastScreenX, lastScreenY, androidMouseButtons, 0f, now, actionButton = changed)
            } else if (!pressed && androidMouseButtons == 0) {
                emitMouseMotion(MotionEvent.ACTION_BUTTON_RELEASE, lastScreenX, lastScreenY, 0, 0f, now, actionButton = changed)
                emitMouseMotion(MotionEvent.ACTION_UP, lastScreenX, lastScreenY, 0, 0f, now)
            } else {
                val act = if (pressed) MotionEvent.ACTION_BUTTON_PRESS else MotionEvent.ACTION_BUTTON_RELEASE
                emitMouseMotion(act, lastScreenX, lastScreenY, androidMouseButtons, 0f, now, actionButton = changed)
            }
            lastMouseButtons = androidMouseButtons
        }

        if (wheelDelta != 0) {
            emitMouseMotion(MotionEvent.ACTION_SCROLL, lastScreenX, lastScreenY, androidMouseButtons, wheelDelta.toFloat(), now)
        }
    }

    fun sendKeyboard(hidModifiers: Int, hidKeyCode: Int) {
        val now = SystemClock.uptimeMillis()
        val prev = heldKeyStroke
        if (hidModifiers == 0 && hidKeyCode == 0) {
            if (prev != null) {
                val upEv = KeyEvent(
                    keyDownTimeMs, now, KeyEvent.ACTION_UP, prev.keyCode,
                    0, 0, KeyCharacterMap.VIRTUAL_KEYBOARD, 0, 0, InputDevice.SOURCE_KEYBOARD
                )
                runCatching { invokeInject(upEv) }
                heldKeyStroke = null
            }
            return
        }

        val mapped = HidKeyMapping.mapHidToAndroidKey(hidModifiers, hidKeyCode) ?: return
        if (prev != null && prev != mapped) {
            val upEv = KeyEvent(
                keyDownTimeMs, now, KeyEvent.ACTION_UP, prev.keyCode,
                0, 0, KeyCharacterMap.VIRTUAL_KEYBOARD, 0, 0, InputDevice.SOURCE_KEYBOARD
            )
            runCatching { invokeInject(upEv) }
        }
        keyDownTimeMs = now
        val downEv = KeyEvent(
            keyDownTimeMs, now, KeyEvent.ACTION_DOWN, mapped.keyCode,
            0, mapped.metaState, KeyCharacterMap.VIRTUAL_KEYBOARD, 0, 0, InputDevice.SOURCE_KEYBOARD
        )
        runCatching { invokeInject(downEv) }
        heldKeyStroke = mapped
    }

    fun reset() {
        val now = SystemClock.uptimeMillis()
        if (lastTipDown) {
            emitStylusMotion(MotionEvent.ACTION_UP, lastScreenX, lastScreenY, 0f, 0, 0, 0, now)
        }
        if (lastInRange) {
            emitStylusMotion(MotionEvent.ACTION_HOVER_EXIT, lastScreenX, lastScreenY, 0f, 0, 0, 0, now)
        }
        sendKeyboard(0, 0)
        if (lastMouseButtons != 0) sendMouse(0, 0)
        lastTipDown = false
        lastInRange = false
        lastStylusButtons = 0
    }

    private fun emitStylusMotion(
        action: Int,
        sx: Float,
        sy: Float,
        pressure: Float,
        tiltX: Int,
        tiltY: Int,
        buttonState: Int,
        eventTime: Long,
        actionButton: Int = 0
    ) {
        val props = arrayOf(
            MotionEvent.PointerProperties().apply {
                id = 0
                toolType = MotionEvent.TOOL_TYPE_STYLUS
            }
        )
        val coords = arrayOf(
            MotionEvent.PointerCoords().apply {
                x = sx
                y = sy
                this.pressure = pressure
                size = 0.1f
                if (tiltX != 0 || tiltY != 0) {
                    val tx = Math.toRadians(tiltX.toDouble())
                    val ty = Math.toRadians(tiltY.toDouble())
                    val tiltVal = hypot(tx, ty).toFloat().coerceIn(0f, (Math.PI / 2.0).toFloat())
                    val orientVal = atan2(sin(tx), cos(tx) * sin(ty)).toFloat()
                    setAxisValue(MotionEvent.AXIS_TILT, tiltVal)
                    setAxisValue(MotionEvent.AXIS_ORIENTATION, orientVal)
                }
            }
        )
        val ev = MotionEvent.obtain(
            if (action == MotionEvent.ACTION_HOVER_ENTER || action == MotionEvent.ACTION_HOVER_MOVE || action == MotionEvent.ACTION_HOVER_EXIT) eventTime else downTimeMs,
            eventTime,
            action,
            1,
            props,
            coords,
            0,
            buttonState,
            1f,
            1f,
            0,
            0,
            InputDevice.SOURCE_STYLUS,
            0
        )
        if (actionButton != 0) {
            runCatching { setActionButtonMethod?.invoke(ev, actionButton) }
        }
        runCatching { invokeInject(ev) }
        ev.recycle()
    }

    private fun emitMouseMotion(
        action: Int,
        sx: Float,
        sy: Float,
        buttonState: Int,
        vScroll: Float,
        eventTime: Long,
        actionButton: Int = 0
    ) {
        val props = arrayOf(
            MotionEvent.PointerProperties().apply {
                id = 0
                toolType = MotionEvent.TOOL_TYPE_MOUSE
            }
        )
        val coords = arrayOf(
            MotionEvent.PointerCoords().apply {
                x = sx
                y = sy
                pressure = if ((buttonState and MotionEvent.BUTTON_PRIMARY) != 0) 1f else 0f
                if (vScroll != 0f) {
                    setAxisValue(MotionEvent.AXIS_VSCROLL, vScroll)
                }
            }
        )
        val ev = MotionEvent.obtain(
            if (action == MotionEvent.ACTION_SCROLL) eventTime else downTimeMs,
            eventTime,
            action,
            1,
            props,
            coords,
            0,
            buttonState,
            1f,
            1f,
            0,
            0,
            InputDevice.SOURCE_MOUSE,
            0
        )
        if (actionButton != 0) {
            runCatching { setActionButtonMethod?.invoke(ev, actionButton) }
        }
        runCatching { invokeInject(ev) }
        ev.recycle()
    }

    private fun invokeInject(event: InputEvent): Boolean {
        val target = injectTarget ?: return false
        val method = injectMethod ?: return false
        val mode = 0 // INJECT_INPUT_EVENT_MODE_ASYNC
        val res = if (method.parameterTypes.size == 3) {
            method.invoke(target, event, mode, Process.INVALID_UID)
        } else {
            method.invoke(target, event, mode)
        }
        return res as? Boolean ?: false
    }

    @SuppressLint("PrivateApi")
    private fun resolveInjectMethod(): Pair<Any, Method>? {
        runCatching {
            val cls = Class.forName("android.hardware.input.InputManagerGlobal")
            val inst = cls.getDeclaredMethod("getInstance").apply { isAccessible = true }.invoke(null)
            if (inst != null) {
                findInjectMethod(cls)?.let { return inst to it }
            }
        }
        runCatching {
            val cls = InputManager::class.java
            val inst = cls.getDeclaredMethod("getInstance").apply { isAccessible = true }.invoke(null)
            if (inst != null) {
                findInjectMethod(cls)?.let { return inst to it }
            }
        }
        return null
    }

    private fun findInjectMethod(cls: Class<*>): Method? {
        return runCatching {
            cls.getDeclaredMethod("injectInputEvent", InputEvent::class.java, Int::class.javaPrimitiveType)
                .apply { isAccessible = true }
        }.getOrElse {
            runCatching {
                cls.getDeclaredMethod(
                    "injectInputEvent",
                    InputEvent::class.java,
                    Int::class.javaPrimitiveType,
                    Int::class.javaPrimitiveType
                ).apply { isAccessible = true }
            }.getOrNull()
        }
    }
}
