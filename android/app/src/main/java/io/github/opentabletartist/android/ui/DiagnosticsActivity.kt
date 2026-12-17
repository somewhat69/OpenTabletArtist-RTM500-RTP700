package io.github.opentabletartist.android.ui

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.os.Bundle
import android.view.InputDevice
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import io.github.opentabletartist.android.backend.ShizukuProcessFallback
import io.github.opentabletartist.android.backend.ShizukuUhidBackend
import io.github.opentabletartist.android.databinding.ActivityDiagnosticsBinding
import io.github.opentabletartist.android.service.TabletService
import io.github.opentabletartist.android.usb.DeviceDiscovery
import io.github.opentabletartist.android.usb.UsbTransport
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

class DiagnosticsActivity : AppCompatActivity() {

    private lateinit var binding: ActivityDiagnosticsBinding
    private lateinit var discovery: DeviceDiscovery
    private val shizukuBackend = ShizukuUhidBackend()
    private val uiScope = CoroutineScope(Dispatchers.Main + Job())

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        binding = ActivityDiagnosticsBinding.inflate(layoutInflater)
        setContentView(binding.root)
        UiInsets.applySystemBarInsets(binding.root)

        discovery = DeviceDiscovery(this)

        binding.inspectUsbButton.setOnClickListener {
            runFullDiagnostics()
        }

        binding.copyDiagButton.setOnClickListener {
            val text = "${binding.liveTelemetryText.text}\n\n${binding.descriptorDumpText.text}"
            val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
            cm.setPrimaryClip(ClipData.newPlainText("OpenTabletArtist Diagnostics", text))
            Toast.makeText(this, "Diagnostics copied.", Toast.LENGTH_SHORT).show()
        }

        uiScope.launch {
            TabletService.driverState.collectLatest { st ->
                binding.liveTelemetryText.text = buildString {
                    appendLine("Running: ${st.running}")
                    appendLine("Status: ${st.statusMessage}")
                    appendLine("Model: ${st.detectedModel.displayName} (${st.detectedModel.keyCount} keys)")
                    if (st.firmwareName.isNotBlank()) appendLine("Firmware: ${st.firmwareName}")
                    appendLine("Limits: ${st.maxX}×${st.maxY} (%.1f×%.1f mm), MaxP=${st.maxPressure}".format(st.widthMm, st.heightMm))
                    appendLine("Keys: ${st.activeKeysLabel}")
                    appendLine("Strip Zone: ${st.stripPosition ?: "idle"} | Coasting: ${st.isCoasting}")
                    if (st.lastHexPacket.isNotBlank()) appendLine("Last HID: ${st.lastHexPacket}")
                }
            }
        }

        runFullDiagnostics()
    }

    private fun runFullDiagnostics() {
        binding.descriptorDumpText.text = "Running USB, InputDevice & Shizuku kernel diagnostics..."
        uiScope.launch {
            val localReport = withContext(Dispatchers.IO) {
                buildString {
                    appendLine("=== Android UsbManager.deviceList ===")
                    val usbDevices = discovery.listAllDevices()
                    if (usbDevices.isEmpty()) {
                        appendLine("(empty)")
                    } else {
                        for (dev in usbDevices) {
                            append(discovery.formatDescriptorSummary(dev))
                            if (discovery.hasPermission(dev)) {
                                appendLine(UsbTransport(discovery.usbManager).inspectDeviceDescriptors(dev))
                            }
                        }
                    }

                    appendLine("\n=== Android InputDevices (External / Stylus / Vendor!=0) ===")
                    val inputs = InputDevice.getDeviceIds()
                        .asList()
                        .mapNotNull { id -> InputDevice.getDevice(id) }
                    val external = inputs.filter { d -> d.vendorId != 0 || d.isExternal }
                    if (external.isEmpty()) {
                        appendLine("(none detected)")
                    } else {
                        for (d in external) {
                            appendLine(
                                "id=${d.id} VID=0x%04X PID=0x%04X external=${d.isExternal} src=0x%X '${d.name}'"
                                    .format(d.vendorId, d.productId, d.sources)
                            )
                        }
                    }
                }
            }
            val shizukuRunning = shizukuBackend.isShizukuRunning()
            val shizukuPermitted = shizukuBackend.hasShizukuPermission()
            binding.descriptorDumpText.text =
                "$localReport\n\n=== Shizuku ===\nRunning=$shizukuRunning Permitted=$shizukuPermitted\nBinding UserService..."

            if (shizukuPermitted) {
                var finished = false
                val timeoutJob = uiScope.launch {
                    delay(2500)
                    if (!finished) {
                        binding.descriptorDumpText.text =
                            "$localReport\n\n=== Shizuku ===\nRunning=$shizukuRunning Permitted=$shizukuPermitted\n" +
                            "UserService timed out (2.5s) — running Shizuku.newProcess fallback probe..."
                        val fallbackReport = withContext(Dispatchers.IO) {
                            ShizukuProcessFallback.runProbe(applicationInfo.sourceDir)
                        }
                        if (!finished) {
                            finished = true
                            binding.descriptorDumpText.text =
                                "$localReport\n\n=== Shizuku (newProcess fallback) ===\n$fallbackReport"
                        }
                    }
                }
                shizukuBackend.bind(allowPipeFallback = false) { connected, msg ->
                    if (!connected) {
                        finished = true
                        timeoutJob.cancel()
                        uiScope.launch {
                            val fallbackReport = withContext(Dispatchers.IO) {
                                ShizukuProcessFallback.runProbe(applicationInfo.sourceDir)
                            }
                            binding.descriptorDumpText.text =
                                "$localReport\n\n=== Shizuku ($msg) ===\n$fallbackReport"
                        }
                        return@bind
                    }
                    uiScope.launch {
                        val kernelText = withContext(Dispatchers.IO) {
                            shizukuBackend.runKernelDiagnostics()
                        }
                        finished = true
                        timeoutJob.cancel()
                        binding.descriptorDumpText.text = "$localReport\n\n$kernelText"
                        shizukuBackend.unbind()
                    }
                }
            } else {
                binding.descriptorDumpText.text =
                    "$localReport\n\n=== Shizuku ===\nRunning=$shizukuRunning Permitted=$shizukuPermitted\n" +
                    "Shizuku not running or not permitted."
            }
        }
    }

    override fun onDestroy() {
        super.onDestroy()
        shizukuBackend.unbind()
        uiScope.cancel()
    }
}
