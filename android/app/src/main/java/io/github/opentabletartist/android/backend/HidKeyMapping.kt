package io.github.opentabletartist.android.backend

/**
 * Pure-JVM mapping from USB HID Usage Page 0x07 keyboard codes & modifier bitmasks
 * to Android KeyEvent keycodes and metastate flags.
 */
object HidKeyMapping {

    // Android KeyEvent keycode constants (verified identical across API 24..36)
    const val KEYCODE_0 = 7
    const val KEYCODE_5 = 12
    const val KEYCODE_B = 30
    const val KEYCODE_E = 33
    const val KEYCODE_M = 41
    const val KEYCODE_Z = 54
    const val KEYCODE_ALT_LEFT = 57
    const val KEYCODE_SHIFT_LEFT = 59
    const val KEYCODE_SPACE = 62
    const val KEYCODE_ENTER = 66
    const val KEYCODE_MINUS = 69
    const val KEYCODE_EQUALS = 70
    const val KEYCODE_LEFT_BRACKET = 71
    const val KEYCODE_RIGHT_BRACKET = 72
    const val KEYCODE_ESCAPE = 111
    const val KEYCODE_CTRL_LEFT = 113

    // Android KeyEvent metaState masks
    const val META_ALT_ON = 0x02
    const val META_ALT_LEFT_ON = 0x10
    const val META_SHIFT_ON = 0x01
    const val META_SHIFT_LEFT_ON = 0x40
    const val META_CTRL_ON = 0x1000
    const val META_CTRL_LEFT_ON = 0x2000

    const val MOD_HID_LEFT_CTRL = 0x01
    const val MOD_HID_LEFT_SHIFT = 0x02
    const val MOD_HID_LEFT_ALT = 0x04

    data class AndroidKeyStroke(
        val keyCode: Int,
        val metaState: Int
    )

    fun mapHidToAndroidKey(hidModifiers: Int, hidKeyCode: Int): AndroidKeyStroke? {
        var meta = 0
        if ((hidModifiers and MOD_HID_LEFT_CTRL) != 0) meta = meta or META_CTRL_ON or META_CTRL_LEFT_ON
        if ((hidModifiers and MOD_HID_LEFT_SHIFT) != 0) meta = meta or META_SHIFT_ON or META_SHIFT_LEFT_ON
        if ((hidModifiers and MOD_HID_LEFT_ALT) != 0) meta = meta or META_ALT_ON or META_ALT_LEFT_ON

        val keyCode = when (hidKeyCode) {
            0x1D -> KEYCODE_Z
            0x05 -> KEYCODE_B
            0x08 -> KEYCODE_E
            0x2C -> KEYCODE_SPACE
            0x2F -> KEYCODE_LEFT_BRACKET
            0x30 -> KEYCODE_RIGHT_BRACKET
            0x2E -> KEYCODE_EQUALS
            0x2D -> KEYCODE_MINUS
            0x10 -> KEYCODE_M
            0x27 -> KEYCODE_0
            0x22 -> KEYCODE_5
            0x29 -> KEYCODE_ESCAPE
            0x28 -> KEYCODE_ENTER
            0x00 -> when {
                (hidModifiers and MOD_HID_LEFT_ALT) != 0 -> KEYCODE_ALT_LEFT
                (hidModifiers and MOD_HID_LEFT_CTRL) != 0 -> KEYCODE_CTRL_LEFT
                (hidModifiers and MOD_HID_LEFT_SHIFT) != 0 -> KEYCODE_SHIFT_LEFT
                else -> 0
            }
            else -> 0
        }

        if (keyCode == 0) return null
        return AndroidKeyStroke(keyCode = keyCode, metaState = meta)
    }
}
