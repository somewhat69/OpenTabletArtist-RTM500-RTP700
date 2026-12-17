package io.github.opentabletartist.android.service

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.hardware.usb.UsbConstants
import android.hardware.usb.UsbDevice
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationCompat
import io.github.opentabletartist.android.backend.ShizukuUhidBackend
import io.github.opentabletartist.android.config.DeviceProfile
import io.github.opentabletartist.android.config.ProfileStore
import io.github.opentabletartist.android.input.CoordinateMapper
import io.github.opentabletartist.android.input.KeyMapper
import io.github.opentabletartist.android.input.MotionTouchEngine
import io.github.opentabletartist.android.input.PenDynamicsProcessor
import io.github.opentabletartist.android.model.TabletModel
import io.github.opentabletartist.android.protocol.ReportDecoder
import io.github.opentabletartist.android.ui.MainActivity
import io.github.opentabletartist.android.usb.DeviceDiscovery
import io.github.opentabletartist.android.usb.HuionInitializer
import io.github.opentabletartist.android.usb.UsbTransport
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import kotlin.math.abs
import kotlin.math.roundToInt

/**
 * Foreground service handling Huion RTM-500 / RTP-700 USB EP 0x81 packets,
 * custom Active Area mapping, Pen Dynamics (pressure curve + smoothing),
 * Motion-based touch / Phone Glide touch strip coasting, hover Right-Click / Mouse click support,
 * and Shizuku /dev/uhid injection.
 */
class TabletService : Service() {

    data class DriverState(
        val running: Boolean = false,
        val statusMessage: String = "Driver stopped",
        val detectedModel: TabletModel = TabletModel.RTP_700,
        val firmwareName: String = "",
        val maxX: Int = TabletModel.RTP_700.defaultMaxX,
        val maxY: Int = TabletModel.RTP_700.defaultMaxY,
        val widthMm: Float = TabletModel.RTP_700.widthMm,
        val heightMm: Float = TabletModel.RTP_700.heightMm,
        val maxPressure: Int = TabletModel.RTP_700.defaultMaxPressure,
        val activeKeysLabel: String = "none",
        val stripPosition: Int? = null,
        val isCoasting: Boolean = false,
        val lastHexPacket: String = ""
    )

    private val serviceScope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private lateinit var discovery: DeviceDiscovery
    private lateinit var transport: UsbTransport
    private lateinit var profileStore: ProfileStore

    private val uhidBackend = ShizukuUhidBackend()
    private val decoder = ReportDecoder()
    private val keyMapper = KeyMapper()
    private val motionEngine = MotionTouchEngine(stripSteps = 7)
    private val dynamicsProcessor = PenDynamicsProcessor()

    private var readerJob: Job? = null
    private var coastJob: Job? = null
    private var rebindJob: Job? = null
    private var detachReceiver: BroadcastReceiver? = null

    private var lastKeyMask: Int = 0
    private var lastKeyPreset: DeviceProfile.ActionPreset? = null
    private var lastPenB1Down: Boolean = false
    private var lastPenB2Down: Boolean = false
    private var activeMouseButtons: Int = 0
    private var stylusHandedOffToMouse: Boolean = false

    @Volatile
    private var userStopped: Boolean = false

    @Volatile
    private var activeModel: TabletModel = TabletModel.RTP_700

    @Volatile
    private var activeFirmware: String = ""

    @Volatile
    private var activeMaxX: Int = TabletModel.RTP_700.defaultMaxX

    @Volatile
    private var activeMaxY: Int = TabletModel.RTP_700.defaultMaxY

    @Volatile
    private var activeWidthMm: Float = TabletModel.RTP_700.widthMm

    @Volatile
    private var activeHeightMm: Float = TabletModel.RTP_700.heightMm

    @Volatile
    private var activeMaxPressure: Int = TabletModel.RTP_700.defaultMaxPressure

    private var rebindAttempts: Int = 0

    override fun onCreate() {
        super.onCreate()
        discovery = DeviceDiscovery(this)
        transport = UsbTransport(discovery.usbManager)
        profileStore = ProfileStore(this)
        profileStore.load()
        createNotificationChannel()
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_STOP -> {
                userStopped = true
                stopDriver("Driver stopped (${nowTime()})")
                stopSelf()
                return START_NOT_STICKY
            }
            ACTION_START, null -> {
                userStopped = false
                rebindAttempts = 0
                val deviceName = intent?.getStringExtra(EXTRA_DEVICE_NAME)
                val fgsError = startForegroundSafely("Starting OpenTabletArtist driver...")
                if (fgsError != null) {
                    failAndStop(fgsError)
                    return START_NOT_STICKY
                }
                startDriver(deviceName)
            }
        }
        return START_STICKY
    }

    override fun onDestroy() {
        super.onDestroy()
        stopDriver("Driver stopped")
        serviceScope.cancel()
    }

    private fun startDriver(deviceName: String?) {
        if (readerJob?.isActive == true) return

        val device = discovery.findDeviceByName(deviceName) ?: discovery.findPreferredDevice()
        if (device == null) {
            failAndStop("No Huion RTM-500 / RTP-700 tablet connected.")
            return
        }
        if (!discovery.hasPermission(device)) {
            failAndStop("USB permission not granted.")
            return
        }
        if (!uhidBackend.hasShizukuPermission()) {
            failAndStop("Shizuku is not running or permission not granted.")
            return
        }

        updateState(running = false, message = "Binding Shizuku /dev/uhid service...")

        detachReceiver = discovery.registerAttachDetachReceiver(
            onAttached = { },
            onDetached = { detached ->
                if (detached == null || detached.deviceName == device.deviceName) {
                    stopDriver("Tablet detached — virtual device destroyed.")
                    stopSelf()
                }
            }
        )

        uhidBackend.bind(applicationInfo.sourceDir) { connected, msg ->
            handleShizukuState(device, connected, msg)
        }
    }

    private fun handleShizukuState(device: UsbDevice, connected: Boolean, msg: String) {
        if (userStopped) return

        if (connected) {
            rebindJob?.cancel()
            rebindJob = null
            rebindAttempts = 0

            if (readerJob?.isActive == true && transport.isOpen) {
                serviceScope.launch(Dispatchers.IO) {
                    val dm = resources.displayMetrics
                    val res = uhidBackend.startVirtualDevice(
                        activeMaxX,
                        activeMaxY,
                        activeMaxPressure,
                        dm.widthPixels,
                        dm.heightPixels
                    )
                    if (res.success) {
                        val recoveredMsg = "Active: ${activeModel.displayName} recovered (${res.modeLabel}) at ${nowTime()}"
                        updateState(running = true, message = recoveredMsg)
                        updateNotification(recoveredMsg)
                    } else {
                        failAndStop("Rebind failed (${nowTime()}): ${res.detail}")
                    }
                }
            } else {
                launchUsbReaderLoop(device)
            }
            return
        }

        if (transport.isOpen && rebindAttempts < MAX_REBIND_ATTEMPTS && uhidBackend.hasShizukuPermission()) {
            rebindAttempts++
            val attempt = rebindAttempts
            val warnMsg = "Shizuku dropped at ${nowTime()}; rebinding ($attempt/$MAX_REBIND_ATTEMPTS)..."
            updateState(running = true, message = warnMsg)
            updateNotification(warnMsg)
            rebindJob?.cancel()
            rebindJob = serviceScope.launch {
                delay(REBIND_BACKOFF_MS)
                if (!userStopped && transport.isOpen) {
                    uhidBackend.rebind(applicationInfo.sourceDir) { reconnected, rebindMsg ->
                        handleShizukuState(device, reconnected, rebindMsg)
                    }
                }
            }
        } else {
            failAndStop("$msg (${nowTime()})")
        }
    }

    private fun launchUsbReaderLoop(device: UsbDevice) {
        readerJob?.cancel()
        readerJob = serviceScope.launch(Dispatchers.IO) {
            val intfIdx = findHidInterfaceIndex(device)
            if (!transport.open(device, interfaceIndex = intfIdx, forceClaim = true)) {
                failAndStop("Failed to claim USB interface $intfIdx.")
                return@launch
            }

            val initResult = HuionInitializer(transport).attemptRawModeInit()
            val params = initResult.parameters
            val initialProfile = ProfileStore.activeProfile.value
            val detected = TabletModel.detect(
                firmwareName = params?.firmwareName,
                maxX = params?.maxX ?: 0,
                override = initialProfile.modelSelector
            )

            val maxX = params?.maxX ?: detected.defaultMaxX
            val maxY = params?.maxY ?: detected.defaultMaxY
            val maxPressure = (params?.maxPressure ?: detected.defaultMaxPressure).coerceAtLeast(1)
            val widthMm = params?.widthMm ?: detected.widthMm
            val heightMm = params?.heightMm ?: detected.heightMm

            activeModel = detected
            activeFirmware = params?.firmwareName.orEmpty()
            activeMaxX = maxX
            activeMaxY = maxY
            activeWidthMm = widthMm
            activeHeightMm = heightMm
            activeMaxPressure = maxPressure

            val dm = resources.displayMetrics
            val startRes = uhidBackend.startVirtualDevice(
                maxX,
                maxY,
                maxPressure,
                dm.widthPixels,
                dm.heightPixels
            )
            if (!startRes.success) {
                failAndStop(startRes.detail)
                return@launch
            }

            val endpoint = transport.findInterruptInEndpoint()
            if (endpoint == null) {
                failAndStop("No Interrupt-IN endpoint on interface $intfIdx.")
                return@launch
            }

            val coordMapper = CoordinateMapper(
                tabletMaxX = maxX,
                tabletMaxY = maxY,
                screenWidth = dm.widthPixels,
                screenHeight = dm.heightPixels
            )

            val activeMsg = "Active: ${detected.displayName} (${maxX}×${maxY}, ${detected.keyCount} keys) via ${startRes.modeLabel}"
            updateState(running = true, message = activeMsg)
            updateNotification(activeMsg)

            val buffer = ByteArray(endpoint.maxPacketSize.coerceAtLeast(16))
            while (isActive && transport.isOpen) {
                val n = transport.readInterrupt(endpoint, buffer, timeoutMs = 150)
                if (n <= 0) continue

                val profile = ProfileStore.activeProfile.value
                val effectiveModel = TabletModel.detect(activeFirmware, activeMaxX, profile.modelSelector)
                activeModel = effectiveModel
                dynamicsProcessor.settings = profile.toDynamicsSettings()
                motionEngine.enableMotionTouch = profile.enableMotionTouch
                motionEngine.motionTouchSpeed = profile.motionTouchSpeed
                motionEngine.motionTouchGlide = profile.motionTouchGlide

                when (val decoded = decoder.decode(buffer, n)) {
                    is ReportDecoder.DecodedReport.Pen -> {
                        val r = decoded.report
                        if (!r.inRange) {
                            dynamicsProcessor.reset()
                        }

                        val normRawPressure = (r.pressure.toDouble() / maxPressure.toDouble()).coerceIn(0.0, 1.0)
                        val isDrawing = r.inRange && (r.tipDown || normRawPressure > 0.0) &&
                            dynamicsProcessor.isDrawing(normRawPressure)

                        val b1Preset = DeviceProfile.ActionPreset.fromId(profile.penB1Action)
                        val b2Preset = DeviceProfile.ActionPreset.fromId(profile.penB2Action)

                        val b1Down = r.inRange && r.button1
                        val b2Down = r.inRange && r.button2

                        val b1SuppressesTip = b1Down && suppressesTip(b1Preset)
                        val b2SuppressesTip = b2Down && suppressesTip(b2Preset)
                        val tipSuppressed = b1SuppressesTip || b2SuppressesTip

                        handlePenKeyboardShortcut(b1Down, lastPenB1Down, b1Preset)
                        lastPenB1Down = b1Down

                        handlePenKeyboardShortcut(b2Down, lastPenB2Down, b2Preset)
                        lastPenB2Down = b2Down

                        var desiredMouseMask = 0
                        if (b1Down && b1Preset.type == DeviceProfile.ActionType.MOUSE_BUTTON) {
                            desiredMouseMask = desiredMouseMask or b1Preset.mouseButtonMask
                        }
                        if (b2Down && b2Preset.type == DeviceProfile.ActionType.MOUSE_BUTTON) {
                            desiredMouseMask = desiredMouseMask or b2Preset.mouseButtonMask
                        }

                        val sendNativeB1 = b1Down && (
                            b1Preset.type == DeviceProfile.ActionType.STYLUS_HOVER_B1 ||
                                b1Preset.type == DeviceProfile.ActionType.NATIVE_STYLUS_B1
                            )
                        val sendNativeB2 = b2Down && (
                            b2Preset.type == DeviceProfile.ActionType.STYLUS_HOVER_B2 ||
                                b2Preset.type == DeviceProfile.ActionType.NATIVE_STYLUS_B2
                            )

                        val mappedRaw = coordMapper.mapToVirtualTablet(
                            rawX = r.x,
                            rawY = r.y,
                            tiltX = r.tiltX,
                            tiltY = r.tiltY,
                            inRange = r.inRange,
                            activeArea = profile.toActiveArea(),
                            mode = profile.pointerMode,
                            sensitivity = profile.pointerSensitivity,
                            rotationDegrees = profile.rotationDegrees
                        )

                        val smoothDrawing = isDrawing && !tipSuppressed
                        val (sx, sy) = dynamicsProcessor.processPositionSample(
                            mappedRaw.x.toDouble(),
                            mappedRaw.y.toDouble(),
                            smoothDrawing
                        )
                        val outX = sx.roundToInt().coerceIn(0, maxX)
                        val outY = sy.roundToInt().coerceIn(0, maxY)

                        val outPressure = if (!r.inRange || tipSuppressed || !dynamicsProcessor.isDrawing(normRawPressure)) {
                            if (!r.inRange || tipSuppressed) dynamicsProcessor.processPressureSample(0.0)
                            0
                        } else {
                            (dynamicsProcessor.processPressureSample(normRawPressure) * maxPressure)
                                .roundToInt()
                                .coerceIn(0, maxPressure)
                        }

                        val outTipDown = r.tipDown && !tipSuppressed && outPressure > 0

                        // Cursor-safe handoff for Mouse Click buttons (BTN_RIGHT/BTN_LEFT/BTN_MIDDLE):
                        // Drop stylus out of range cleanly before/during the mouse button press, then restore.
                        if (desiredMouseMask != 0) {
                            if (!stylusHandedOffToMouse) {
                                uhidBackend.sendStylus(outX, outY, 0, mappedRaw.tiltX, mappedRaw.tiltY, false, false, false, false)
                                stylusHandedOffToMouse = true
                            }
                            if (desiredMouseMask != activeMouseButtons) {
                                activeMouseButtons = desiredMouseMask
                                uhidBackend.sendMouse(activeMouseButtons, 0, 0, 0)
                            }
                        } else {
                            if (activeMouseButtons != 0) {
                                activeMouseButtons = 0
                                uhidBackend.sendMouse(0, 0, 0, 0)
                            }
                            stylusHandedOffToMouse = false
                            uhidBackend.sendStylus(
                                x = outX,
                                y = outY,
                                pressure = outPressure,
                                tiltX = mappedRaw.tiltX,
                                tiltY = mappedRaw.tiltY,
                                inRange = r.inRange,
                                tipDown = outTipDown,
                                btn1 = sendNativeB1,
                                btn2 = sendNativeB2
                            )
                        }

                        _driverState.value = _driverState.value.copy(lastHexPacket = decoded.rawHex)
                    }

                    is ReportDecoder.DecodedReport.Auxiliary -> {
                        val aux = decoded.report
                        if (aux.touchStripPosition != null || aux.pressedKeyMask == 0) {
                            val steps = motionEngine.onTouchStripPosition(aux.touchStripPosition)
                            if (steps != 0) {
                                dispatchTouchStripSteps(steps, profile.touchStripMode)
                            }
                            if (aux.touchStripPosition == null && motionEngine.isCoasting) {
                                ensureCoastLoopRunning()
                            } else if (aux.touchStripPosition != null && !motionEngine.isCoasting) {
                                coastJob?.cancel()
                            }
                        }

                        val keyCount = effectiveModel.keyCount
                        if (aux.pressedKeyMask != lastKeyMask) {
                            lastKeyMask = aux.pressedKeyMask
                            val matchedPreset = keyMapper.resolvePreset(aux, profile, keyCount)
                            if (lastKeyPreset != matchedPreset) {
                                if (lastKeyPreset?.type == DeviceProfile.ActionType.KEYBOARD) {
                                    uhidBackend.sendKey(0, 0)
                                }
                                if (matchedPreset?.type == DeviceProfile.ActionType.KEYBOARD) {
                                    uhidBackend.sendKey(matchedPreset.modifiers, matchedPreset.hidKeyCode)
                                }
                                lastKeyPreset = matchedPreset
                            }
                        }

                        _driverState.value = _driverState.value.copy(
                            activeKeysLabel = keyMapper.formatActiveKeys(aux, keyCount),
                            stripPosition = aux.touchStripPosition,
                            isCoasting = motionEngine.isCoasting,
                            lastHexPacket = decoded.rawHex
                        )
                    }

                    is ReportDecoder.DecodedReport.Unknown -> {
                        _driverState.value = _driverState.value.copy(lastHexPacket = decoded.rawHex)
                    }
                }
            }
        }
    }

    private fun suppressesTip(preset: DeviceProfile.ActionPreset): Boolean = when (preset.type) {
        DeviceProfile.ActionType.STYLUS_HOVER_B1,
        DeviceProfile.ActionType.STYLUS_HOVER_B2,
        DeviceProfile.ActionType.MOUSE_BUTTON -> true
        else -> false
    }

    private fun handlePenKeyboardShortcut(
        isDown: Boolean,
        wasDown: Boolean,
        preset: DeviceProfile.ActionPreset
    ) {
        if (preset.type != DeviceProfile.ActionType.KEYBOARD) return
        if (isDown && !wasDown) {
            uhidBackend.sendKey(preset.modifiers, preset.hidKeyCode)
        } else if (!isDown && wasDown) {
            uhidBackend.sendKey(0, 0)
        }
    }

    private fun ensureCoastLoopRunning() {
        if (coastJob?.isActive == true) return
        coastJob = serviceScope.launch(Dispatchers.IO) {
            while (isActive && transport.isOpen && motionEngine.isCoasting) {
                delay(MotionTouchEngine.COAST_TICK_INTERVAL_MS)
                val steps = motionEngine.stepCoast()
                if (steps != 0) {
                    val mode = ProfileStore.activeProfile.value.touchStripMode
                    dispatchTouchStripSteps(steps, mode)
                }
            }
            _driverState.value = _driverState.value.copy(isCoasting = false)
        }
    }

    private fun dispatchTouchStripSteps(steps: Int, mode: DeviceProfile.TouchStripMode) {
        if (steps == 0 || mode == DeviceProfile.TouchStripMode.DISABLED) return
        when (mode) {
            DeviceProfile.TouchStripMode.VERTICAL_SCROLL ->
                emitWheelInChunks(-steps)
            DeviceProfile.TouchStripMode.VERTICAL_SCROLL_INVERTED ->
                emitWheelInChunks(steps)
            DeviceProfile.TouchStripMode.BRUSH_SIZE -> {
                val preset = if (steps < 0) DeviceProfile.ActionPreset.SIZE_UP else DeviceProfile.ActionPreset.SIZE_DOWN
                repeat(abs(steps).coerceAtMost(8)) { tapShortcut(preset) }
            }
            DeviceProfile.TouchStripMode.ZOOM_KEYS -> {
                val preset = if (steps < 0) DeviceProfile.ActionPreset.ZOOM_IN else DeviceProfile.ActionPreset.ZOOM_OUT
                repeat(abs(steps).coerceAtMost(8)) { tapShortcut(preset) }
            }
            DeviceProfile.TouchStripMode.UNDO_REDO -> {
                val preset = if (steps < 0) DeviceProfile.ActionPreset.REDO else DeviceProfile.ActionPreset.UNDO
                repeat(abs(steps).coerceAtMost(6)) { tapShortcut(preset) }
            }
            DeviceProfile.TouchStripMode.DISABLED -> Unit
        }
    }

    private fun emitWheelInChunks(wheelSteps: Int) {
        var remaining = wheelSteps
        while (remaining != 0) {
            val chunk = remaining.coerceIn(-127, 127)
            uhidBackend.sendMouse(activeMouseButtons, 0, 0, chunk)
            remaining -= chunk
        }
    }

    private fun tapShortcut(preset: DeviceProfile.ActionPreset) {
        uhidBackend.sendKey(preset.modifiers, preset.hidKeyCode)
        uhidBackend.sendKey(0, 0)
    }

    private fun failAndStop(reason: String) {
        stopDriver(reason)
        stopSelf()
    }

    private fun stopDriver(message: String) {
        coastJob?.cancel()
        coastJob = null
        motionEngine.reset(clearAccumulators = true)
        dynamicsProcessor.reset()
        rebindJob?.cancel()
        rebindJob = null
        readerJob?.cancel()
        readerJob = null
        discovery.unregisterReceiverSafely(detachReceiver)
        detachReceiver = null
        if (activeMouseButtons != 0) {
            activeMouseButtons = 0
            uhidBackend.sendMouse(0, 0, 0, 0)
        }
        stylusHandedOffToMouse = false
        uhidBackend.unbind()
        transport.close()
        lastKeyMask = 0
        lastKeyPreset = null
        lastPenB1Down = false
        lastPenB2Down = false
        updateState(running = false, message = message)
    }

    private fun nowTime(): String =
        SimpleDateFormat("HH:mm:ss", Locale.US).format(Date())

    private fun updateState(running: Boolean, message: String) {
        _driverState.value = DriverState(
            running = running,
            statusMessage = message,
            detectedModel = activeModel,
            firmwareName = activeFirmware,
            maxX = activeMaxX,
            maxY = activeMaxY,
            widthMm = activeWidthMm,
            heightMm = activeHeightMm,
            maxPressure = activeMaxPressure
        )
    }

    private fun findHidInterfaceIndex(device: UsbDevice): Int {
        for (i in 0 until device.interfaceCount) {
            if (device.getInterface(i).interfaceClass == UsbConstants.USB_CLASS_HID) return i
        }
        return 0
    }

    private fun createNotificationChannel() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(
                CHANNEL_ID,
                "OpenTabletArtist Driver",
                NotificationManager.IMPORTANCE_LOW
            )
            val nm = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
            nm.createNotificationChannel(channel)
        }
    }

    private fun buildNotification(contentText: String): Notification {
        val openIntent = PendingIntent.getActivity(
            this,
            0,
            Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_IMMUTABLE
        )
        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setContentTitle("OpenTabletArtist RTM-500/RTP-700")
            .setContentText(contentText)
            .setSmallIcon(io.github.opentabletartist.android.R.drawable.ic_tablet_notif)
            .setContentIntent(openIntent)
            .setOngoing(true)
            .build()
    }

    private fun startForegroundSafely(contentText: String): String? {
        val notif = buildNotification(contentText)
        return runCatching {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                startForeground(
                    NOTIFICATION_ID,
                    notif,
                    ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE
                )
            } else {
                startForeground(NOTIFICATION_ID, notif)
            }
            null
        }.getOrElse { err ->
            "FGS blocked (${err.javaClass.simpleName}: ${err.message})"
        }
    }

    private fun updateNotification(contentText: String) {
        val nm = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
        nm.notify(NOTIFICATION_ID, buildNotification(contentText))
    }

    companion object {
        const val ACTION_START = "io.github.opentabletartist.android.ACTION_START_DRIVER"
        const val ACTION_STOP = "io.github.opentabletartist.android.ACTION_STOP_DRIVER"
        const val EXTRA_DEVICE_NAME = "extra_device_name"

        private const val CHANNEL_ID = "ota_android_driver_channel"
        private const val NOTIFICATION_ID = 5007

        private const val MAX_REBIND_ATTEMPTS = 3
        private const val REBIND_BACKOFF_MS = 1000L

        private val _driverState = MutableStateFlow(DriverState())
        val driverState: StateFlow<DriverState> = _driverState
    }
}
