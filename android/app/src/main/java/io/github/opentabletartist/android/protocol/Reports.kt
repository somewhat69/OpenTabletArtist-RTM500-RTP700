package io.github.opentabletartist.android.protocol

data class PenReport(
    val x: Int,
    val y: Int,
    val pressure: Int,
    val tiltX: Int = 0,
    val tiltY: Int = 0,
    val tipDown: Boolean = false,
    val button1: Boolean = false,
    val button2: Boolean = false,
    val inRange: Boolean = false
)

data class AuxiliaryReport(
    val pressedKeyMask: Int = 0,
    val touchStripPosition: Int? = null
)
