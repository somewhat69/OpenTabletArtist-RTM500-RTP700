package io.github.opentabletartist.android.input

import io.github.opentabletartist.android.config.DeviceProfile
import io.github.opentabletartist.android.protocol.AuxiliaryReport

/**
 * Translates Huion hardware buttons (K1-K4 on RTM-500, K1-K6 on RTP-700, or K1-K10)
 * respecting active key count when inverting for left-handed (180°) orientation.
 */
class KeyMapper {

    fun resolvePressedKeys(report: AuxiliaryReport, maxKeys: Int = 10): List<Int> {
        val keys = mutableListOf<Int>()
        for (bit in 0 until maxKeys.coerceIn(1, MAX_BITS)) {
            if ((report.pressedKeyMask and (1 shl bit)) != 0) {
                keys.add(bit + 1)
            }
        }
        return keys
    }

    fun resolvePreset(
        report: AuxiliaryReport,
        profile: DeviceProfile,
        activeKeyCount: Int
    ): DeviceProfile.ActionPreset? {
        val count = activeKeyCount.coerceIn(1, MAX_BITS)
        val firstKey = resolvePressedKeys(report, count).firstOrNull() ?: return null
        val mappedKey = if (profile.invertKeyOrder && firstKey in 1..count) {
            (count + 1) - firstKey
        } else {
            firstKey
        }
        val actionId = profile.keyBindings["K$mappedKey"] ?: return null
        val preset = DeviceProfile.ActionPreset.fromId(actionId)
        return preset.takeIf { it.type != DeviceProfile.ActionType.NONE }
    }

    fun formatActiveKeys(report: AuxiliaryReport, maxKeys: Int = 10): String {
        val keys = resolvePressedKeys(report, maxKeys)
        return if (keys.isEmpty()) {
            "none (mask=0x%04X)".format(report.pressedKeyMask)
        } else {
            val labels = keys.joinToString("+") { "K$it" }
            "$labels (mask=0x%04X)".format(report.pressedKeyMask)
        }
    }

    companion object {
        private const val MAX_BITS = 16
    }
}
