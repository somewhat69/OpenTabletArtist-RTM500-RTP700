package io.github.opentabletartist.android.usb

import java.nio.charset.StandardCharsets

/**
 * Queries Huion / UC-Logic USB string descriptors (0xC8, 0xC9, 0xCA, 0x64)
 * to switch RTM-500 / RTP-700 out of Android phone mode into full-surface raw HID mode
 * and read hardware coordinates, pressure, LPI, and firmware name.
 */
class HuionInitializer(private val transport: UsbTransport) {

    data class TabletParameters(
        val maxX: Int,
        val maxY: Int,
        val maxPressure: Int,
        val resolutionLpi: Int,
        val firmwareName: String = ""
    ) {
        val widthMm: Float
            get() {
                val lpi = resolutionLpi.takeIf { it > 0 } ?: 5080
                return (maxX.toFloat() / lpi) * 25.4f
            }

        val heightMm: Float
            get() {
                val lpi = resolutionLpi.takeIf { it > 0 } ?: 5080
                return (maxY.toFloat() / lpi) * 25.4f
            }
    }

    data class ProbeEntry(
        val descriptorIndex: Int,
        val byteCount: Int,
        val hex: String,
        val decodedText: String = ""
    )

    data class InitResult(
        val success: Boolean,
        val probes: List<ProbeEntry> = emptyList(),
        val parameters: TabletParameters? = null,
        val message: String = ""
    )

    fun attemptRawModeInit(): InitResult {
        if (!transport.isOpen) {
            return InitResult(success = false, message = "USB transport is not open.")
        }

        val probes = mutableListOf<ProbeEntry>()
        var parsedParams: TabletParameters? = null
        var firmwareName = ""

        for (index in PROBE_INDICES) {
            val raw = transport.readStringDescriptor(index)
            if (raw != null && raw.isNotEmpty()) {
                val hex = raw.joinToString(" ") { "%02X".format(it) }
                val text = if (index == DESC_FIRMWARE_NAME || index == DESC_INTERNAL_NAME) {
                    decodeUsbString(raw)
                } else {
                    ""
                }
                if (index == DESC_FIRMWARE_NAME && text.isNotBlank()) {
                    firmwareName = text
                }
                if (index == DESC_PARAMETERS_V2 && parsedParams == null) {
                    parsedParams = parseParametersDescriptorV2(raw)
                } else if (index == DESC_PARAMETERS_V1 && parsedParams == null) {
                    parsedParams = parseParametersDescriptorV1(raw)
                }
                probes.add(ProbeEntry(index, raw.size, hex, text))
            } else {
                probes.add(ProbeEntry(index, 0, "(no response)"))
            }
        }

        val finalParams = parsedParams?.copy(firmwareName = firmwareName)
        val anyResponded = probes.any { it.byteCount > 0 }
        val message = when {
            finalParams != null -> "Raw-mode init succeeded ($firmwareName: ${finalParams.maxX}x${finalParams.maxY}, P=${finalParams.maxPressure})."
            anyResponded -> "Probes responded without parsed specs."
            else -> "No Huion descriptors responded."
        }

        return InitResult(
            success = anyResponded,
            probes = probes,
            parameters = finalParams,
            message = message
        )
    }

    companion object {
        const val DESC_PARAMETERS_V2 = 0xC8
        const val DESC_FIRMWARE_NAME = 0xC9
        const val DESC_INTERNAL_NAME = 0xCA
        const val DESC_PARAMETERS_V1 = 0x64

        val PROBE_INDICES = intArrayOf(
            DESC_PARAMETERS_V2,
            DESC_FIRMWARE_NAME,
            DESC_INTERNAL_NAME,
            DESC_PARAMETERS_V1
        )

        fun parseParametersDescriptorV2(raw: ByteArray): TabletParameters? {
            if (raw.size < 12) return null
            val maxX = readUInt24LE(raw, 2)
            val maxY = readUInt24LE(raw, 5)
            val maxPressure = readUInt16LE(raw, 8)
            val resolution = readUInt16LE(raw, 10)
            if (maxX <= 0 || maxY <= 0) return null
            return TabletParameters(maxX, maxY, maxPressure, resolution)
        }

        fun parseParametersDescriptorV1(raw: ByteArray): TabletParameters? {
            if (raw.size < 12) return null
            val maxX = readUInt16LE(raw, 2)
            val maxY = readUInt16LE(raw, 4)
            val maxPressure = readUInt16LE(raw, 8)
            val resolution = readUInt16LE(raw, 10)
            if (maxX <= 0 || maxY <= 0) return null
            return TabletParameters(maxX, maxY, maxPressure, resolution)
        }

        fun decodeUsbString(raw: ByteArray): String {
            if (raw.size <= 2) return ""
            return String(raw, 2, raw.size - 2, StandardCharsets.UTF_16LE)
                .trim { it <= ' ' || it == '\u0000' }
        }

        private fun readUInt16LE(buf: ByteArray, offset: Int): Int {
            return (buf[offset].toInt() and 0xFF) or
                ((buf[offset + 1].toInt() and 0xFF) shl 8)
        }

        private fun readUInt24LE(buf: ByteArray, offset: Int): Int {
            return (buf[offset].toInt() and 0xFF) or
                ((buf[offset + 1].toInt() and 0xFF) shl 8) or
                ((buf[offset + 2].toInt() and 0xFF) shl 16)
        }
    }
}
