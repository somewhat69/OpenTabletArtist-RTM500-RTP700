package io.github.opentabletartist.android.config

import io.github.opentabletartist.android.backend.UhidProtocol
import io.github.opentabletartist.android.input.ActiveAreaConfig
import io.github.opentabletartist.android.input.CoordinateMapper
import io.github.opentabletartist.android.input.MotionTouchEngine
import io.github.opentabletartist.android.input.PenDynamicsSettings
import io.github.opentabletartist.android.input.PressureCurveSettings
import io.github.opentabletartist.android.model.TabletModel

/**
 * Persistent configuration profile for OpenTabletArtist Android (Huion RTM-500 & RTP-700).
 */
data class DeviceProfile(
    val name: String = "RTM-500 / RTP-700 Profile",
    val modelSelector: TabletModel.Selector = TabletModel.Selector.AUTO,
    val pointerMode: CoordinateMapper.Mode = CoordinateMapper.Mode.ABSOLUTE,
    val pointerSensitivity: Float = 1.0f,
    val rotationDegrees: Int = 0,
    val invertKeyOrder: Boolean = false,
    val autoStartOnUsbAttach: Boolean = false,
    val areaLeftFrac: Float = 0f,
    val areaTopFrac: Float = 0f,
    val areaWidthFrac: Float = 1f,
    val areaHeightFrac: Float = 1f,
    val pressureSoftness: Float = 0f,
    val pressureInputMin: Float = 0f,
    val pressureInputMax: Float = 1f,
    val pressureOutputMin: Float = 0f,
    val pressureOutputMax: Float = 1f,
    val pressureCutBelowMin: Boolean = false,
    val pressureSmoothing: Float = 0f,
    val positionSmoothing: Float = 0f,
    val smoothAfterCurve: Boolean = true,
    val touchStripMode: TouchStripMode = TouchStripMode.VERTICAL_SCROLL,
    val enableMotionTouch: Boolean = true,
    val motionTouchSpeed: Float = MotionTouchEngine.DEFAULT_MOTION_SPEED,
    val motionTouchGlide: Float = MotionTouchEngine.DEFAULT_MOTION_GLIDE,
    val penB1Action: String = ActionPreset.EYEDROPPER.id,
    val penB2Action: String = ActionPreset.STYLUS_HOVER_RIGHT.id,
    val keyBindings: Map<String, String> = defaultKeyBindings()
) {

    fun toActiveArea(): ActiveAreaConfig =
        ActiveAreaConfig(areaLeftFrac, areaTopFrac, areaWidthFrac, areaHeightFrac).sanitized()

    fun toDynamicsSettings(): PenDynamicsSettings =
        PenDynamicsSettings(
            curve = PressureCurveSettings(
                softness = pressureSoftness.toDouble(),
                inputMin = pressureInputMin.toDouble(),
                inputMax = pressureInputMax.toDouble(),
                outputMin = pressureOutputMin.toDouble(),
                outputMax = pressureOutputMax.toDouble(),
                cutBelowMin = pressureCutBelowMin
            ).sanitized(),
            pressureSmoothing = pressureSmoothing.toDouble().coerceIn(0.0, PenDynamicsSettings.MAX_PRESSURE_SMOOTHING),
            positionSmoothing = positionSmoothing.toDouble().coerceIn(0.0, PenDynamicsSettings.MAX_POSITION_SMOOTHING),
            smoothAfterCurve = smoothAfterCurve
        )

    enum class TouchStripMode(val id: String, val label: String) {
        VERTICAL_SCROLL("vertical_scroll", "Vertical Scroll (Wheel)"),
        VERTICAL_SCROLL_INVERTED("vertical_scroll_inv", "Inverted Scroll (Natural)"),
        BRUSH_SIZE("brush_size", "Brush Size ([ / ])"),
        ZOOM_KEYS("zoom_keys", "Canvas Zoom (Ctrl+= / Ctrl+-)"),
        UNDO_REDO("undo_redo", "Step Undo / Redo (Ctrl+Z / Ctrl+Shift+Z)"),
        DISABLED("disabled", "Disabled");

        companion object {
            fun fromId(id: String?): TouchStripMode =
                entries.firstOrNull { it.id == id } ?: VERTICAL_SCROLL
        }
    }

    enum class ActionType {
        NONE,
        KEYBOARD,
        STYLUS_HOVER_B1,
        STYLUS_HOVER_B2,
        NATIVE_STYLUS_B1,
        NATIVE_STYLUS_B2,
        MOUSE_BUTTON
    }

    enum class ActionPreset(
        val id: String,
        val label: String,
        val type: ActionType,
        val modifiers: Int = 0,
        val hidKeyCode: Int = 0,
        val mouseButtonMask: Int = 0
    ) {
        NONE("none", "Disabled / None", ActionType.NONE),

        // Hover-safe right-click & mouse buttons
        STYLUS_HOVER_RIGHT(
            "stylus_hover_right",
            "Right-Click (Stylus Hover, Tip-Safe)",
            ActionType.STYLUS_HOVER_B1
        ),
        MOUSE_RIGHT(
            "mouse_right",
            "Mouse Right-Click (BTN_RIGHT)",
            ActionType.MOUSE_BUTTON,
            mouseButtonMask = UhidProtocol.MOUSE_BTN_RIGHT
        ),
        MOUSE_LEFT(
            "mouse_left",
            "Mouse Left-Click (BTN_LEFT)",
            ActionType.MOUSE_BUTTON,
            mouseButtonMask = UhidProtocol.MOUSE_BTN_LEFT
        ),
        MOUSE_MIDDLE(
            "mouse_middle",
            "Mouse Middle-Click (BTN_MIDDLE)",
            ActionType.MOUSE_BUTTON,
            mouseButtonMask = UhidProtocol.MOUSE_BTN_MIDDLE
        ),
        STYLUS_HOVER_B2(
            "stylus_hover_b2",
            "Secondary Stylus (Hover Tip-Safe)",
            ActionType.STYLUS_HOVER_B2
        ),
        NATIVE_STYLUS_B1(
            "native_b1",
            "Raw Stylus B1 (BTN_STYLUS)",
            ActionType.NATIVE_STYLUS_B1
        ),
        NATIVE_STYLUS_B2(
            "native_b2",
            "Raw Stylus B2 (BTN_STYLUS2)",
            ActionType.NATIVE_STYLUS_B2
        ),

        // Drawing shortcuts (HID Usage Page 0x07)
        UNDO("undo", "Undo (Ctrl+Z)", ActionType.KEYBOARD, MOD_LEFT_CTRL, 0x1D),
        REDO("redo", "Redo (Ctrl+Shift+Z)", ActionType.KEYBOARD, MOD_LEFT_CTRL or MOD_LEFT_SHIFT, 0x1D),
        BRUSH("brush", "Brush Tool (B)", ActionType.KEYBOARD, 0, 0x05),
        ERASER("eraser", "Eraser Tool (E)", ActionType.KEYBOARD, 0, 0x08),
        EYEDROPPER("eyedropper", "Eyedropper (Hold Alt)", ActionType.KEYBOARD, MOD_LEFT_ALT, 0x00),
        PAN("pan", "Pan Canvas (Hold Space)", ActionType.KEYBOARD, 0, 0x2C),
        SIZE_UP("size_up", "Increase Brush Size (])", ActionType.KEYBOARD, 0, 0x30),
        SIZE_DOWN("size_down", "Decrease Brush Size ([)", ActionType.KEYBOARD, 0, 0x2F),
        ZOOM_IN("zoom_in", "Zoom In (Ctrl+=)", ActionType.KEYBOARD, MOD_LEFT_CTRL, 0x2E),
        ZOOM_OUT("zoom_out", "Zoom Out (Ctrl+-)", ActionType.KEYBOARD, MOD_LEFT_CTRL, 0x2D),
        MIRROR("mirror", "Mirror Canvas (M)", ActionType.KEYBOARD, 0, 0x10),
        FIT_VIEW("fit_view", "Reset Zoom / Fit (Ctrl+0)", ActionType.KEYBOARD, MOD_LEFT_CTRL, 0x27),
        ROTATE_RESET("rotate_reset", "Reset Rotation (5)", ActionType.KEYBOARD, 0, 0x22),
        CTRL_HOLD("ctrl", "Hold Ctrl", ActionType.KEYBOARD, MOD_LEFT_CTRL, 0x00),
        SHIFT_HOLD("shift", "Hold Shift", ActionType.KEYBOARD, MOD_LEFT_SHIFT, 0x00),
        ALT_HOLD("alt", "Hold Alt", ActionType.KEYBOARD, MOD_LEFT_ALT, 0x00),
        ESCAPE("esc", "Escape (Esc)", ActionType.KEYBOARD, 0, 0x29),
        ENTER("enter", "Enter / Confirm", ActionType.KEYBOARD, 0, 0x28);

        companion object {
            fun fromId(id: String?): ActionPreset =
                entries.firstOrNull { it.id == id } ?: NONE
        }
    }

    fun toJson(): String = buildString {
        append("{\n")
        append("  \"name\": \"${escapeJson(name)}\",\n")
        append("  \"modelSelector\": \"${modelSelector.id}\",\n")
        append("  \"pointerMode\": \"${pointerMode.name}\",\n")
        append("  \"pointerSensitivity\": $pointerSensitivity,\n")
        append("  \"rotationDegrees\": $rotationDegrees,\n")
        append("  \"invertKeyOrder\": $invertKeyOrder,\n")
        append("  \"autoStartOnUsbAttach\": $autoStartOnUsbAttach,\n")
        append("  \"areaLeftFrac\": $areaLeftFrac,\n")
        append("  \"areaTopFrac\": $areaTopFrac,\n")
        append("  \"areaWidthFrac\": $areaWidthFrac,\n")
        append("  \"areaHeightFrac\": $areaHeightFrac,\n")
        append("  \"pressureSoftness\": $pressureSoftness,\n")
        append("  \"pressureInputMin\": $pressureInputMin,\n")
        append("  \"pressureInputMax\": $pressureInputMax,\n")
        append("  \"pressureOutputMin\": $pressureOutputMin,\n")
        append("  \"pressureOutputMax\": $pressureOutputMax,\n")
        append("  \"pressureCutBelowMin\": $pressureCutBelowMin,\n")
        append("  \"pressureSmoothing\": $pressureSmoothing,\n")
        append("  \"positionSmoothing\": $positionSmoothing,\n")
        append("  \"smoothAfterCurve\": $smoothAfterCurve,\n")
        append("  \"touchStripMode\": \"${touchStripMode.id}\",\n")
        append("  \"enableMotionTouch\": $enableMotionTouch,\n")
        append("  \"motionTouchSpeed\": $motionTouchSpeed,\n")
        append("  \"motionTouchGlide\": $motionTouchGlide,\n")
        append("  \"penB1Action\": \"$penB1Action\",\n")
        append("  \"penB2Action\": \"$penB2Action\",\n")
        append("  \"keyBindings\": {\n")
        val keys = (1..10).map { "K$it" }
        keys.forEachIndexed { idx, key ->
            val v = keyBindings[key] ?: ActionPreset.NONE.id
            val comma = if (idx < keys.lastIndex) "," else ""
            append("    \"$key\": \"${escapeJson(v)}\"$comma\n")
        }
        append("  }\n")
        append("}")
    }

    companion object {
        const val MOD_LEFT_CTRL = 0x01
        const val MOD_LEFT_SHIFT = 0x02
        const val MOD_LEFT_ALT = 0x04

        fun defaultKeyBindings(): Map<String, String> = linkedMapOf(
            "K1" to ActionPreset.UNDO.id,
            "K2" to ActionPreset.REDO.id,
            "K3" to ActionPreset.ERASER.id,
            "K4" to ActionPreset.PAN.id,
            "K5" to ActionPreset.SIZE_DOWN.id,
            "K6" to ActionPreset.SIZE_UP.id,
            "K7" to ActionPreset.ZOOM_IN.id,
            "K8" to ActionPreset.ZOOM_OUT.id,
            "K9" to ActionPreset.EYEDROPPER.id,
            "K10" to ActionPreset.BRUSH.id
        )

        fun fromJson(json: String): DeviceProfile {
            fun extractString(key: String, default: String): String {
                val regex = Regex("\"$key\"\\s*:\\s*\"([^\"]*)\"")
                return regex.find(json)?.groupValues?.get(1) ?: default
            }

            fun extractFloat(key: String, default: Float): Float {
                val regex = Regex("\"$key\"\\s*:\\s*(-?[0-9]+(?:\\.[0-9]+)?)")
                return regex.find(json)?.groupValues?.get(1)?.toFloatOrNull() ?: default
            }

            fun extractInt(key: String, default: Int): Int {
                val regex = Regex("\"$key\"\\s*:\\s*(-?[0-9]+)")
                return regex.find(json)?.groupValues?.get(1)?.toIntOrNull() ?: default
            }

            fun extractBoolean(key: String, default: Boolean): Boolean {
                val regex = Regex("\"$key\"\\s*:\\s*(true|false)")
                return regex.find(json)?.groupValues?.get(1)?.toBooleanStrictOrNull() ?: default
            }

            val defaults = defaultKeyBindings()
            val keys = LinkedHashMap<String, String>()
            for (i in 1..10) {
                val k = "K$i"
                keys[k] = extractString(k, defaults[k] ?: ActionPreset.NONE.id)
            }

            val rawRot = extractInt("rotationDegrees", 0)
            val rotation = if (rawRot in setOf(0, 90, 180, 270)) rawRot else 0

            val area = ActiveAreaConfig(
                leftFrac = extractFloat("areaLeftFrac", 0f),
                topFrac = extractFloat("areaTopFrac", 0f),
                widthFrac = extractFloat("areaWidthFrac", 1f),
                heightFrac = extractFloat("areaHeightFrac", 1f)
            ).sanitized()

            val curve = PressureCurveSettings(
                softness = extractFloat("pressureSoftness", 0f).toDouble(),
                inputMin = extractFloat("pressureInputMin", 0f).toDouble(),
                inputMax = extractFloat("pressureInputMax", 1f).toDouble(),
                outputMin = extractFloat("pressureOutputMin", 0f).toDouble(),
                outputMax = extractFloat("pressureOutputMax", 1f).toDouble(),
                cutBelowMin = extractBoolean("pressureCutBelowMin", false)
            ).sanitized()

            return DeviceProfile(
                name = extractString("name", "RTM-500 / RTP-700 Profile"),
                modelSelector = TabletModel.Selector.fromId(extractString("modelSelector", TabletModel.Selector.AUTO.id)),
                pointerMode = runCatching {
                    CoordinateMapper.Mode.valueOf(extractString("pointerMode", CoordinateMapper.Mode.ABSOLUTE.name))
                }.getOrDefault(CoordinateMapper.Mode.ABSOLUTE),
                pointerSensitivity = extractFloat("pointerSensitivity", 1.0f).coerceIn(0.25f, 3.0f),
                rotationDegrees = rotation,
                invertKeyOrder = extractBoolean("invertKeyOrder", false),
                autoStartOnUsbAttach = extractBoolean("autoStartOnUsbAttach", false),
                areaLeftFrac = area.leftFrac,
                areaTopFrac = area.topFrac,
                areaWidthFrac = area.widthFrac,
                areaHeightFrac = area.heightFrac,
                pressureSoftness = curve.softness.toFloat(),
                pressureInputMin = curve.inputMin.toFloat(),
                pressureInputMax = curve.inputMax.toFloat(),
                pressureOutputMin = curve.outputMin.toFloat(),
                pressureOutputMax = curve.outputMax.toFloat(),
                pressureCutBelowMin = curve.cutBelowMin,
                pressureSmoothing = extractFloat("pressureSmoothing", 0f).coerceIn(0f, 0.5f),
                positionSmoothing = extractFloat("positionSmoothing", 0f).coerceIn(0f, 0.25f),
                smoothAfterCurve = extractBoolean("smoothAfterCurve", true),
                touchStripMode = TouchStripMode.fromId(extractString("touchStripMode", TouchStripMode.VERTICAL_SCROLL.id)),
                enableMotionTouch = extractBoolean("enableMotionTouch", true),
                motionTouchSpeed = extractFloat("motionTouchSpeed", MotionTouchEngine.DEFAULT_MOTION_SPEED)
                    .coerceIn(MotionTouchEngine.MIN_MOTION_SPEED, MotionTouchEngine.MAX_MOTION_SPEED),
                motionTouchGlide = extractFloat("motionTouchGlide", MotionTouchEngine.DEFAULT_MOTION_GLIDE)
                    .coerceIn(MotionTouchEngine.MIN_MOTION_GLIDE, MotionTouchEngine.MAX_MOTION_GLIDE),
                penB1Action = extractString("penB1Action", ActionPreset.EYEDROPPER.id),
                penB2Action = extractString("penB2Action", ActionPreset.STYLUS_HOVER_RIGHT.id),
                keyBindings = keys
            )
        }

        private fun escapeJson(value: String): String =
            value.replace("\\", "\\\\").replace("\"", "\\\"")
    }
}
