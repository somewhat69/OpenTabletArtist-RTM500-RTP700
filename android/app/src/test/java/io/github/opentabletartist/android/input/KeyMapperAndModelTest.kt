package io.github.opentabletartist.android.input

import io.github.opentabletartist.android.config.DeviceProfile
import io.github.opentabletartist.android.model.TabletModel
import io.github.opentabletartist.android.protocol.AuxiliaryReport
import org.junit.Assert.assertEquals
import org.junit.Test

class KeyMapperAndModelTest {

    @Test
    fun detectsRtm500AndRtp700FromFirmwareOrMaxX() {
        assertEquals(TabletModel.RTM_500, TabletModel.detect("HUION_T19h_220101", 44199))
        assertEquals(TabletModel.RTP_700, TabletModel.detect("HUION_T19k_220101", 55880))
        assertEquals(TabletModel.RTM_500, TabletModel.detect("", 44199))
        assertEquals(TabletModel.RTP_700, TabletModel.detect("", 55880))
    }

    @Test
    fun invertKeyOrderFlipsAcrossActualKeyCount4And6() {
        val mapper = KeyMapper()
        val profile = DeviceProfile(
            invertKeyOrder = true,
            keyBindings = mapOf(
                "K1" to DeviceProfile.ActionPreset.UNDO.id,
                "K4" to DeviceProfile.ActionPreset.PAN.id,
                "K6" to DeviceProfile.ActionPreset.ZOOM_OUT.id
            )
        )

        // RTM-500 (4 keys): pressing physical K1 (bit 0) -> resolves K4
        val rtmPressK1 = AuxiliaryReport(pressedKeyMask = 0x0001)
        assertEquals(
            DeviceProfile.ActionPreset.PAN,
            mapper.resolvePreset(rtmPressK1, profile, activeKeyCount = 4)
        )

        // RTP-700 (6 keys): pressing physical K1 (bit 0) -> resolves K6
        assertEquals(
            DeviceProfile.ActionPreset.ZOOM_OUT,
            mapper.resolvePreset(rtmPressK1, profile, activeKeyCount = 6)
        )
    }
}
