package io.github.opentabletartist.android.model

/**
 * Hardware model definitions and auto-detection for Huion Inspiroy RTM-500 and RTP-700.
 */
enum class TabletModel(
    val id: String,
    val displayName: String,
    val firmwarePrefix: String,
    val defaultMaxX: Int,
    val defaultMaxY: Int,
    val widthMm: Float,
    val heightMm: Float,
    val defaultMaxPressure: Int,
    val defaultLpi: Int,
    val keyCount: Int,
    val touchStripZones: Int
) {
    RTM_500(
        id = "rtm500",
        displayName = "Huion Inspiroy RTM-500",
        firmwarePrefix = "HUION_T19h",
        defaultMaxX = 44199,
        defaultMaxY = 27599,
        widthMm = 220.995f,
        heightMm = 137.995f,
        defaultMaxPressure = 8191,
        defaultLpi = 5080,
        keyCount = 4,
        touchStripZones = 7
    ),
    RTP_700(
        id = "rtp700",
        displayName = "Huion Inspiroy RTP-700",
        firmwarePrefix = "HUION_T19k",
        defaultMaxX = 55880,
        defaultMaxY = 34920,
        widthMm = 279.4f,
        heightMm = 174.6f,
        defaultMaxPressure = 8191,
        defaultLpi = 5080,
        keyCount = 6,
        touchStripZones = 7
    ),
    GENERIC_HUION(
        id = "generic",
        displayName = "Huion Inspiroy (Generic)",
        firmwarePrefix = "HUION",
        defaultMaxX = 55880,
        defaultMaxY = 34920,
        widthMm = 279.4f,
        heightMm = 174.6f,
        defaultMaxPressure = 8191,
        defaultLpi = 5080,
        keyCount = 10,
        touchStripZones = 7
    );

    enum class Selector(val id: String, val label: String) {
        AUTO("auto", "Auto-detect (RTM-500 / RTP-700)"),
        RTM_500("rtm500", "Huion RTM-500 (4 Keys K1–K4)"),
        RTP_700("rtp700", "Huion RTP-700 (6 Keys K1–K6)"),
        GENERIC_10("generic10", "Other Inspiroy (10 Keys K1–K10)");

        companion object {
            fun fromId(id: String?): Selector =
                entries.firstOrNull { it.id == id } ?: AUTO
        }
    }

    companion object {
        fun detect(
            firmwareName: String?,
            maxX: Int,
            override: Selector = Selector.AUTO
        ): TabletModel {
            return when (override) {
                Selector.RTM_500 -> RTM_500
                Selector.RTP_700 -> RTP_700
                Selector.GENERIC_10 -> GENERIC_HUION
                Selector.AUTO -> {
                    val fw = firmwareName.orEmpty().uppercase()
                    when {
                        fw.startsWith("HUION_T19H") -> RTM_500
                        fw.startsWith("HUION_T19K") -> RTP_700
                        maxX in 1..48000 -> RTM_500
                        else -> RTP_700
                    }
                }
            }
        }
    }
}
