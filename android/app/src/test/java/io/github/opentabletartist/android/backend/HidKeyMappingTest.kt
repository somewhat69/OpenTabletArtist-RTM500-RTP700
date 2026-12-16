package io.github.opentabletartist.android.backend

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test

class HidKeyMappingTest {

    @Test
    fun mapsShortcutWithModifiersAndSingleModifiers() {
        val undo = HidKeyMapping.mapHidToAndroidKey(HidKeyMapping.MOD_HID_LEFT_CTRL, 0x1D)
        assertNotNull(undo)
        assertEquals(HidKeyMapping.KEYCODE_Z, undo!!.keyCode)
        assertEquals(HidKeyMapping.META_CTRL_ON or HidKeyMapping.META_CTRL_LEFT_ON, undo.metaState)

        val altHold = HidKeyMapping.mapHidToAndroidKey(HidKeyMapping.MOD_HID_LEFT_ALT, 0x00)
        assertNotNull(altHold)
        assertEquals(HidKeyMapping.KEYCODE_ALT_LEFT, altHold!!.keyCode)

        assertNull(HidKeyMapping.mapHidToAndroidKey(0, 0))
    }
}
