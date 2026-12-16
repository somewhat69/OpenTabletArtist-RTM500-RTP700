package io.github.opentabletartist.android.ui

import android.Manifest
import android.content.BroadcastReceiver
import android.content.Intent
import android.content.pm.PackageManager
import android.hardware.usb.UsbDevice
import android.hardware.usb.UsbManager
import android.os.Build
import android.os.Bundle
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import android.view.InputDevice
import io.github.opentabletartist.android.R
import io.github.opentabletartist.android.backend.ShizukuUhidBackend
import io.github.opentabletartist.android.config.ProfileStore
import io.github.opentabletartist.android.databinding.ActivityMainBinding
import io.github.opentabletartist.android.model.TabletModel
import io.github.opentabletartist.android.service.TabletService
import io.github.opentabletartist.android.usb.DeviceDiscovery
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.launch
import rikka.shizuku.Shizuku

class MainActivity : AppCompatActivity() {

    private lateinit var binding: ActivityMainBinding
    private lateinit var discovery: DeviceDiscovery
    private lateinit var profileStore: ProfileStore
    private val shizukuBackend = ShizukuUhidBackend()
    private val uiScope = CoroutineScope(Dispatchers.Main + Job())

    private var activeDevice: UsbDevice? = null
    private var usbLifecycleReceiver: BroadcastReceiver? = null
    private var permissionReceiver: BroadcastReceiver? = null

    private val shizukuPermissionListener =
        Shizuku.OnRequestPermissionResultListener { _, grantResult ->
            val granted = grantResult == PackageManager.PERMISSION_GRANTED
            Toast.makeText(
                this,
                if (granted) "Shizuku permission granted." else "Shizuku permission denied.",
                Toast.LENGTH_SHORT
            ).show()
            updateUiState()
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        binding = ActivityMainBinding.inflate(layoutInflater)
        setContentView(binding.root)
        UiInsets.applySystemBarInsets(binding.root)

        discovery = DeviceDiscovery(this)
        profileStore = ProfileStore(this)
        profileStore.load()

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 101)
        }

        Shizuku.addRequestPermissionResultListener(shizukuPermissionListener)

        binding.permissionButton.setOnClickListener {
            activeDevice?.let { dev -> discovery.requestPermission(dev) }
        }

        binding.shizukuPermissionButton.setOnClickListener {
            if (!shizukuBackend.isShizukuRunning()) {
                Toast.makeText(this, "Start Shizuku first (via Wireless Debugging).", Toast.LENGTH_LONG).show()
            } else {
                shizukuBackend.requestShizukuPermission()
            }
        }

        binding.driverToggleButton.setOnClickListener {
            if (TabletService.driverState.value.running) {
                startService(Intent(this, TabletService::class.java).apply {
                    action = TabletService.ACTION_STOP
                })
            } else {
                val intent = Intent(this, TabletService::class.java).apply {
                    action = TabletService.ACTION_START
                    activeDevice?.let { putExtra(TabletService.EXTRA_DEVICE_NAME, it.deviceName) }
                }
                runCatching {
                    ContextCompat.startForegroundService(this, intent)
                }.onFailure { err ->
                    val msg = "Service start failed: ${err.javaClass.simpleName}: ${err.message}"
                    binding.driverStatusText.text = msg
                    Toast.makeText(this, msg, Toast.LENGTH_LONG).show()
                }
            }
        }

        binding.configButton.setOnClickListener {
            startActivity(Intent(this, ConfigActivity::class.java))
        }

        binding.diagnosticsButton.setOnClickListener {
            startActivity(Intent(this, DiagnosticsActivity::class.java))
        }

        uiScope.launch {
            TabletService.driverState.collectLatest {
                updateUiState()
            }
        }

        handleIntentDevice(intent)
        scanDevices("App started")
    }

    override fun onStart() {
        super.onStart()
        usbLifecycleReceiver = discovery.registerAttachDetachReceiver(
            onAttached = { dev ->
                activeDevice = dev ?: discovery.findPreferredDevice()
                scanDevices("USB device attached")
                maybeAutoStartDriver(activeDevice)
            },
            onDetached = {
                scanDevices("USB device detached")
            }
        )
        permissionReceiver = discovery.registerPermissionReceiver { dev, granted ->
            Toast.makeText(
                this,
                if (granted) "USB permission granted." else "USB permission denied — check HyperOS OTG / popup permission.",
                Toast.LENGTH_LONG
            ).show()
            scanDevices(if (granted) "USB permitted" else "USB denied")
            if (granted) maybeAutoStartDriver(dev)
        }
        scanDevices("Refreshed")
    }

    override fun onResume() {
        super.onResume()
        scanDevices("Resumed")
    }

    override fun onStop() {
        super.onStop()
        discovery.unregisterReceiverSafely(usbLifecycleReceiver)
        discovery.unregisterReceiverSafely(permissionReceiver)
        usbLifecycleReceiver = null
        permissionReceiver = null
    }

    override fun onDestroy() {
        super.onDestroy()
        Shizuku.removeRequestPermissionResultListener(shizukuPermissionListener)
        uiScope.cancel()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleIntentDevice(intent)
        scanDevices("USB intent received")
    }

    private fun handleIntentDevice(intent: Intent?) {
        if (intent?.action == UsbManager.ACTION_USB_DEVICE_ATTACHED) {
            DeviceDiscovery.extractUsbDevice(intent)?.let { dev ->
                activeDevice = dev
                maybeAutoStartDriver(dev)
            }
        }
    }

    private fun maybeAutoStartDriver(device: UsbDevice?) {
        if (device == null || device.vendorId != DeviceDiscovery.HUION_VENDOR_ID) return
        if (!ProfileStore.activeProfile.value.autoStartOnUsbAttach) return
        if (TabletService.driverState.value.running) return
        if (!discovery.hasPermission(device) || !shizukuBackend.hasShizukuPermission()) return

        runCatching {
            ContextCompat.startForegroundService(
                this,
                Intent(this, TabletService::class.java).apply {
                    action = TabletService.ACTION_START
                    putExtra(TabletService.EXTRA_DEVICE_NAME, device.deviceName)
                }
            )
        }
    }

    private fun scanDevices(reason: String) {
        val all = discovery.listAllDevices()
        val huion = discovery.findHuionDevices()
        activeDevice = huion.firstOrNull() ?: all.firstOrNull()

        val selected = activeDevice
        val permitted = selected != null && discovery.hasPermission(selected)
        binding.permissionButton.isEnabled = selected != null && !permitted

        val huionInput = InputDevice.getDeviceIds()
            .asList()
            .mapNotNull { id -> InputDevice.getDevice(id) }
            .firstOrNull { dev -> dev.vendorId == DeviceDiscovery.HUION_VENDOR_ID }

        binding.usbStatusText.text = when {
            huion.isNotEmpty() -> {
                val dev = huion.first()
                val perm = if (discovery.hasPermission(dev)) "Permitted" else "Permission needed"
                "Huion Detected (0x%04X:0x%04X) — %s".format(dev.vendorId, dev.productId, perm)
            }
            huionInput != null -> {
                "Huion HID active in kernel (${huionInput.name} 0x%04X:0x%04X), hidden from UsbManager — check Diagnostics".format(
                    huionInput.vendorId,
                    huionInput.productId
                )
            }
            all.isNotEmpty() -> "No Huion tablet found (${all.size} other USB device(s))"
            else -> getString(R.string.status_idle)
        }

        binding.deviceLogText.text = if (all.isEmpty()) {
            "[$reason] No USB OTG devices attached."
        } else {
            "[$reason]\n" + all.joinToString("\n") { discovery.formatDescriptorSummary(it) }
        }

        updateUiState()
    }

    private fun updateUiState() {
        val shizukuRunning = shizukuBackend.isShizukuRunning()
        val shizukuPermitted = shizukuBackend.hasShizukuPermission()
        val usbPermitted = activeDevice != null && discovery.hasPermission(activeDevice!!)
        val state = TabletService.driverState.value
        val profile = ProfileStore.activeProfile.value

        val shizukuLabel = when {
            shizukuPermitted -> "Permitted (uid=2000 uhid)"
            shizukuRunning -> "Running — tap Grant Shizuku"
            else -> "Not running (start via Wireless Debugging)"
        }

        binding.driverStatusText.text = "Shizuku: $shizukuLabel\nDriver: ${state.statusMessage}"
        binding.shizukuPermissionButton.isEnabled = shizukuRunning && !shizukuPermitted
        binding.driverToggleButton.isEnabled = state.running || (usbPermitted && shizukuPermitted)
        binding.driverToggleButton.setText(
            if (state.running) R.string.btn_stop_driver else R.string.btn_start_driver
        )

        val effectiveModel = if (state.running) {
            state.detectedModel
        } else {
            TabletModel.detect(state.firmwareName, state.maxX, profile.modelSelector)
        }
        val area = profile.toActiveArea()
        val areaText = if (area.isFullSurface()) {
            "Full (%.0f×%.0f mm)".format(effectiveModel.widthMm, effectiveModel.heightMm)
        } else {
            "%.1f×%.1f mm".format(
                area.widthMm(effectiveModel.widthMm),
                area.heightMm(effectiveModel.heightMm)
            )
        }
        val glideText = if (profile.enableMotionTouch) "Glide ${profile.motionTouchGlide}×" else "Step"
        binding.telemetrySummaryText.text =
            "${effectiveModel.displayName} (${effectiveModel.keyCount} keys) · Area: $areaText · Strip: $glideText · Keys: ${state.activeKeysLabel}"
    }
}
