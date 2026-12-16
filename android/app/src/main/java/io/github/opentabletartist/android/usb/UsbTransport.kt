package io.github.opentabletartist.android.usb

import android.hardware.usb.UsbConstants
import android.hardware.usb.UsbDevice
import android.hardware.usb.UsbDeviceConnection
import android.hardware.usb.UsbEndpoint
import android.hardware.usb.UsbInterface
import android.hardware.usb.UsbManager

/**
 * Manages USB connection lifecycle, interface claiming, control transfers, and interrupt transfers.
 */
class UsbTransport(private val usbManager: UsbManager) {

    @Volatile
    private var connection: UsbDeviceConnection? = null

    @Volatile
    private var claimedInterface: UsbInterface? = null

    private val extraClaimedInterfaces = mutableListOf<UsbInterface>()

    @Volatile
    private var activeDevice: UsbDevice? = null

    val isOpen: Boolean
        get() = connection != null

    @Synchronized
    fun open(device: UsbDevice, interfaceIndex: Int = 0, forceClaim: Boolean = true): Boolean {
        close()
        val conn = usbManager.openDevice(device) ?: return false
        if (interfaceIndex !in 0 until device.interfaceCount) {
            conn.close()
            return false
        }
        val intf = device.getInterface(interfaceIndex)
        if (!conn.claimInterface(intf, forceClaim)) {
            conn.close()
            return false
        }
        connection = conn
        claimedInterface = intf
        activeDevice = device
        return true
    }

    fun findInterruptInEndpoint(intf: UsbInterface? = claimedInterface): UsbEndpoint? {
        if (intf == null) return null
        for (i in 0 until intf.endpointCount) {
            val ep = intf.getEndpoint(i)
            if (ep.direction == UsbConstants.USB_DIR_IN &&
                ep.type == UsbConstants.USB_ENDPOINT_XFER_INT
            ) {
                return ep
            }
        }
        return null
    }

    fun controlTransfer(
        requestType: Int,
        request: Int,
        value: Int,
        index: Int,
        buffer: ByteArray?,
        length: Int = buffer?.size ?: 0,
        timeoutMs: Int = DEFAULT_TIMEOUT_MS
    ): Int {
        val conn = connection ?: return -1
        return conn.controlTransfer(requestType, request, value, index, buffer, length, timeoutMs)
    }

    fun readInterrupt(
        endpoint: UsbEndpoint,
        buffer: ByteArray,
        timeoutMs: Int = DEFAULT_TIMEOUT_MS
    ): Int {
        val conn = connection ?: return -1
        return conn.bulkTransfer(endpoint, buffer, buffer.size, timeoutMs)
    }

    fun inspectDeviceDescriptors(device: UsbDevice): String {
        val conn = usbManager.openDevice(device)
            ?: return "Failed to open USB device (check permission)."
        return try {
            buildString {
                appendLine("=== Full USB Descriptor Inspection ===")
                appendLine("Device: ${device.deviceName}")
                appendLine("VID: 0x%04X  PID: 0x%04X".format(device.vendorId, device.productId))
                appendLine("Serial: ${runCatching { conn.serial }.getOrNull() ?: "unavailable"}")
                val raw = conn.rawDescriptors
                if (raw != null && raw.isNotEmpty()) {
                    appendLine("Raw USB Descriptors (${raw.size} B):")
                    appendLine(formatHexDump(raw))
                }
                for (i in 0 until device.interfaceCount) {
                    val intf = device.getInterface(i)
                    appendLine(
                        "Interface [$i] id=${intf.id} class=${intf.interfaceClass}/${intf.interfaceSubclass}/${intf.interfaceProtocol} " +
                            "endpoints=${intf.endpointCount}"
                    )
                }
            }
        } finally {
            runCatching { conn.close() }
        }
    }

    fun readStringDescriptor(
        index: Int,
        langId: Int = LANG_ID_EN_US,
        timeoutMs: Int = PROBE_TIMEOUT_MS
    ): ByteArray? {
        val buf = ByteArray(256)
        val n = controlTransfer(
            requestType = USB_DIR_IN or USB_TYPE_STANDARD or USB_RECIP_DEVICE,
            request = USB_REQ_GET_DESCRIPTOR,
            value = (USB_DT_STRING shl 8) or (index and 0xFF),
            index = langId,
            buffer = buf,
            timeoutMs = timeoutMs
        )
        return if (n > 0) buf.copyOf(n) else null
    }

    @Synchronized
    fun close() {
        val conn = connection
        val intf = claimedInterface
        if (conn != null) {
            for (extra in extraClaimedInterfaces) {
                runCatching { conn.releaseInterface(extra) }
            }
            extraClaimedInterfaces.clear()
            if (intf != null) {
                runCatching { conn.releaseInterface(intf) }
            }
            runCatching { conn.close() }
        }
        claimedInterface = null
        connection = null
        activeDevice = null
    }

    companion object {
        const val DEFAULT_TIMEOUT_MS = 1000
        const val PROBE_TIMEOUT_MS = 400
        const val USB_DIR_IN = 0x80
        const val USB_TYPE_STANDARD = 0x00
        const val USB_RECIP_DEVICE = 0x00
        const val USB_REQ_GET_DESCRIPTOR = 0x06
        const val USB_DT_STRING = 0x03
        const val LANG_ID_EN_US = 0x0409

        fun formatHexDump(bytes: ByteArray, bytesPerLine: Int = 16): String = buildString {
            var offset = 0
            while (offset < bytes.size) {
                val end = minOf(offset + bytesPerLine, bytes.size)
                append("%04X: ".format(offset))
                for (i in offset until end) {
                    append("%02X ".format(bytes[i]))
                }
                appendLine()
                offset = end
            }
        }
    }
}
