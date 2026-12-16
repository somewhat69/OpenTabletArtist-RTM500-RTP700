package io.github.opentabletartist.android.ui

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.os.Bundle
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import io.github.opentabletartist.android.databinding.ActivityDiagnosticsBinding
import io.github.opentabletartist.android.service.TabletService
import io.github.opentabletartist.android.usb.DeviceDiscovery
import io.github.opentabletartist.android.usb.UsbTransport
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

class DiagnosticsActivity : AppCompatActivity() {

    private lateinit var binding: ActivityDiagnosticsBinding
    private lateinit var discovery: DeviceDiscovery
    private val uiScope = CoroutineScope(Dispatchers.Main + Job())

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        binding = ActivityDiagnosticsBinding.inflate(layoutInflater)
        setContentView(binding.root)

        discovery = DeviceDiscovery(this)

        binding.inspectUsbButton.setOnClickListener {
            val device = discovery.findPreferredDevice()
            if (device == null) {
                binding.descriptorDumpText.text = "No USB device connected."
                return@setOnClickListener
            }
            if (!discovery.hasPermission(device)) {
                Toast.makeText(this, "Grant USB permission first.", Toast.LENGTH_SHORT).show()
                return@setOnClickListener
            }
            binding.descriptorDumpText.text = "Reading USB descriptors..."
            uiScope.launch {
                val dump = withContext(Dispatchers.IO) {
                    UsbTransport(discovery.usbManager).inspectDeviceDescriptors(device)
                }
                binding.descriptorDumpText.text = dump
            }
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
    }

    override fun onDestroy() {
        super.onDestroy()
        uiScope.cancel()
    }
}
