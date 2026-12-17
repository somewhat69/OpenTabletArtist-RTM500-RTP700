package io.github.opentabletartist.android.ui

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.os.Bundle
import android.view.Gravity
import android.view.View
import android.widget.AdapterView
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.Spinner
import android.widget.TextView
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import io.github.opentabletartist.android.R
import io.github.opentabletartist.android.config.DeviceProfile
import io.github.opentabletartist.android.config.ProfileStore
import io.github.opentabletartist.android.databinding.ActivityConfigBinding
import io.github.opentabletartist.android.input.ActiveAreaConfig
import io.github.opentabletartist.android.input.CoordinateMapper
import io.github.opentabletartist.android.input.MotionTouchEngine
import io.github.opentabletartist.android.input.PressureCurveSettings
import io.github.opentabletartist.android.model.TabletModel
import io.github.opentabletartist.android.service.TabletService
import kotlin.math.roundToInt

class ConfigActivity : AppCompatActivity() {

    private lateinit var binding: ActivityConfigBinding
    private lateinit var profileStore: ProfileStore

    private val modelSelectors = TabletModel.Selector.entries
    private val rotationOptions = listOf(
        0 to "0° — Standard Right-Handed (Keys Left)",
        180 to "180° — Left-Handed (Keys Right)",
        90 to "90° — Portrait (Keys Top)",
        270 to "270° — Portrait (Keys Bottom)"
    )
    private val pointerModes = CoordinateMapper.Mode.entries
    private val stripModes = DeviceProfile.TouchStripMode.entries
    private val allPresets = DeviceProfile.ActionPreset.entries
    private val keyOnlyPresets = allPresets.filter {
        it.type == DeviceProfile.ActionType.NONE || it.type == DeviceProfile.ActionType.KEYBOARD
    }

    private val keySpinners = LinkedHashMap<String, Spinner>()
    private val savedKeyValues = LinkedHashMap<String, String>()
    private var currentArea: ActiveAreaConfig = ActiveAreaConfig.FULL
    private var suppressDepth = 0

    private val isSuppressed: Boolean
        get() = suppressDepth > 0

    private inline fun suppressingChanges(block: () -> Unit) {
        suppressDepth++
        try {
            block()
        } finally {
            suppressDepth = (suppressDepth - 1).coerceAtLeast(0)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        try {
            binding = ActivityConfigBinding.inflate(layoutInflater)
            setContentView(binding.root)
            UiInsets.applySystemBarInsets(binding.root)

            profileStore = ProfileStore(this)
            val profile = profileStore.load()
            savedKeyValues.putAll(profile.keyBindings)

            setupSpinners()
            setupListeners()
            applyProfileToUi(profile)
        } catch (t: Throwable) {
            showCrashFallback(t)
        }
    }

    private fun showCrashFallback(t: Throwable) {
        val trace = android.util.Log.getStackTraceString(t)
        val scroll = ScrollView(this).apply { setBackgroundColor(0xFF16111C.toInt()) }
        val box = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(36, 48, 36, 48)
        }
        val title = TextView(this).apply {
            text = "Config screen error (tap Copy to share)"
            textSize = 18f
            setTextColor(0xFFEC4899.toInt())
        }
        val copyBtn = Button(this).apply {
            text = "Copy Crash Stack"
            setOnClickListener {
                val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                cm.setPrimaryClip(ClipData.newPlainText("Config Crash", trace))
                Toast.makeText(this@ConfigActivity, "Copied crash trace", Toast.LENGTH_SHORT).show()
            }
        }
        val body = TextView(this).apply {
            text = trace
            textSize = 12f
            setTextColor(0xFFF8F5FA.toInt())
        }
        box.addView(title)
        box.addView(copyBtn)
        box.addView(body)
        scroll.addView(box)
        setContentView(scroll)
        UiInsets.applySystemBarInsets(scroll)
    }

    private fun makeSpinnerAdapter(items: List<String>): ArrayAdapter<String> =
        ArrayAdapter(this, R.layout.spinner_item_ota, items).apply {
            setDropDownViewResource(R.layout.spinner_item_ota)
        }

    private fun setupSpinners() {
        binding.modelSpinner.adapter = makeSpinnerAdapter(modelSelectors.map { it.label })
        binding.rotationSpinner.adapter = makeSpinnerAdapter(rotationOptions.map { it.second })
        binding.pointerModeSpinner.adapter = makeSpinnerAdapter(pointerModes.map { it.label })
        binding.touchStripSpinner.adapter = makeSpinnerAdapter(stripModes.map { it.label })
        binding.penB1Spinner.adapter = makeSpinnerAdapter(allPresets.map { it.label })
        binding.penB2Spinner.adapter = makeSpinnerAdapter(allPresets.map { it.label })
    }

    private fun rebuildKeySpinners(keyCount: Int, modelLabel: String) {
        val count = keyCount.coerceIn(1, 10)
        binding.expressKeysTitle.text = "6. Express Keys — $modelLabel (K1–K$count)"

        for ((k, sp) in keySpinners) {
            val idx = sp.selectedItemPosition
            if (idx in keyOnlyPresets.indices) {
                savedKeyValues[k] = keyOnlyPresets[idx].id
            }
        }

        binding.keysContainer.removeAllViews()
        keySpinners.clear()

        for (i in 1..count) {
            val keyName = "K$i"
            val row = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                setPadding(0, 6, 0, 6)
            }
            val label = TextView(this).apply {
                text = keyName
                width = (68 * resources.displayMetrics.density).toInt()
                setTextColor(0xFFF8F5FA.toInt())
                setTypeface(null, android.graphics.Typeface.BOLD)
            }
            val spinner = Spinner(this).apply {
                layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
                adapter = makeSpinnerAdapter(keyOnlyPresets.map { it.label })
            }
            val targetId = savedKeyValues[keyName] ?: DeviceProfile.ActionPreset.NONE.id
            val presetIdx = keyOnlyPresets.indexOfFirst { it.id == targetId }.coerceAtLeast(0)
            spinner.setSelection(presetIdx, false)
            spinner.onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
                override fun onItemSelected(parent: AdapterView<*>?, view: View?, pos: Int, id: Long) {
                    if (!isSuppressed && pos in keyOnlyPresets.indices) {
                        savedKeyValues[keyName] = keyOnlyPresets[pos].id
                        saveLive()
                    }
                }

                override fun onNothingSelected(parent: AdapterView<*>?) = Unit
            }

            row.addView(label)
            row.addView(spinner)
            binding.keysContainer.addView(row)
            keySpinners[keyName] = spinner
        }
    }

    private fun setupListeners() {
        val simpleSpinnerSave = object : AdapterView.OnItemSelectedListener {
            override fun onItemSelected(parent: AdapterView<*>?, view: View?, pos: Int, id: Long) {
                if (isSuppressed) return
                if (parent == binding.modelSpinner) {
                    updateModelPreviewAndKeys()
                } else if (parent == binding.rotationSpinner && pos in rotationOptions.indices) {
                    val deg = rotationOptions[pos].first
                    suppressingChanges {
                        if (deg == 180) binding.invertKeysCheckBox.isChecked = true
                        else if (deg == 0) binding.invertKeysCheckBox.isChecked = false
                    }
                    binding.activeAreaPreview.rotationDegrees = deg
                }
                saveLive()
            }

            override fun onNothingSelected(parent: AdapterView<*>?) = Unit
        }

        binding.modelSpinner.onItemSelectedListener = simpleSpinnerSave
        binding.rotationSpinner.onItemSelectedListener = simpleSpinnerSave
        binding.pointerModeSpinner.onItemSelectedListener = simpleSpinnerSave
        binding.touchStripSpinner.onItemSelectedListener = simpleSpinnerSave
        binding.penB1Spinner.onItemSelectedListener = simpleSpinnerSave
        binding.penB2Spinner.onItemSelectedListener = simpleSpinnerSave

        binding.invertKeysCheckBox.setOnCheckedChangeListener { _, _ -> if (!isSuppressed) saveLive() }
        binding.autoStartCheckBox.setOnCheckedChangeListener { _, _ -> if (!isSuppressed) saveLive() }
        binding.motionTouchCheckBox.setOnCheckedChangeListener { _, _ ->
            updateMotionLabels()
            if (!isSuppressed) saveLive()
        }
        binding.cutBelowMinCheckBox.setOnCheckedChangeListener { _, _ ->
            updateCurvePreview()
            if (!isSuppressed) saveLive()
        }

        val seekSave = object : SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(seekBar: SeekBar?, progress: Int, fromUser: Boolean) {
                if (!fromUser) return
                when (seekBar) {
                    binding.sensitivitySeekBar -> updateSensitivityLabel()
                    binding.areaWidthSeekBar, binding.areaHeightSeekBar,
                    binding.areaXSeekBar, binding.areaYSeekBar -> syncAreaFromSeekBars()
                    binding.motionSpeedSeekBar, binding.motionGlideSeekBar -> updateMotionLabels()
                    binding.softnessSeekBar, binding.inputMinSeekBar, binding.inputMaxSeekBar,
                    binding.outputMaxSeekBar, binding.pressureSmoothSeekBar, binding.positionSmoothSeekBar ->
                        updateCurvePreview()
                }
                if (!isSuppressed) saveLive()
            }

            override fun onStartTrackingTouch(seekBar: SeekBar?) = Unit
            override fun onStopTrackingTouch(seekBar: SeekBar?) = Unit
        }

        listOf(
            binding.sensitivitySeekBar,
            binding.areaWidthSeekBar,
            binding.areaHeightSeekBar,
            binding.areaXSeekBar,
            binding.areaYSeekBar,
            binding.motionSpeedSeekBar,
            binding.motionGlideSeekBar,
            binding.softnessSeekBar,
            binding.inputMinSeekBar,
            binding.inputMaxSeekBar,
            binding.outputMaxSeekBar,
            binding.pressureSmoothSeekBar,
            binding.positionSmoothSeekBar
        ).forEach { it.setOnSeekBarChangeListener(seekSave) }

        binding.activeAreaPreview.onAreaDragged = { dragged ->
            currentArea = dragged
            syncSeekBarsFromArea()
            if (!isSuppressed) saveLive()
        }

        binding.areaFullButton.setOnClickListener {
            currentArea = ActiveAreaConfig.FULL
            syncSeekBarsFromArea()
            saveLive()
        }

        binding.areaMatchAspectButton.setOnClickListener {
            val model = resolveEffectiveModel()
            val dm = resources.displayMetrics
            val rot = rotationOptions.getOrElse(binding.rotationSpinner.selectedItemPosition) { 0 to "" }.first
            currentArea = ActiveAreaConfig.matchScreenAspect(
                tabletWidthMm = model.widthMm,
                tabletHeightMm = model.heightMm,
                screenWidthPx = dm.widthPixels,
                screenHeightPx = dm.heightPixels,
                rotationDegrees = rot
            )
            syncSeekBarsFromArea()
            saveLive()
        }

        binding.areaCompactButton.setOnClickListener {
            currentArea = ActiveAreaConfig(0.20f, 0.20f, 0.60f, 0.60f)
            syncSeekBarsFromArea()
            saveLive()
        }

        binding.curveLinearButton.setOnClickListener {
            applyCurvePreset(softness = 0f, inMin = 0f, inMax = 1f, outMax = 1f, cut = false)
        }
        binding.curveLightButton.setOnClickListener {
            applyCurvePreset(softness = 0.45f, inMin = 0f, inMax = 0.90f, outMax = 1f, cut = false)
        }
        binding.curveHeavyButton.setOnClickListener {
            applyCurvePreset(softness = -0.40f, inMin = 0.03f, inMax = 1f, outMax = 1f, cut = false)
        }
        binding.curveDeadzoneButton.setOnClickListener {
            applyCurvePreset(softness = 0.15f, inMin = 0.08f, inMax = 0.95f, outMax = 1f, cut = true)
        }

        binding.saveProfileButton.setOnClickListener {
            saveLive()
            Toast.makeText(this, "Profile saved & applied.", Toast.LENGTH_SHORT).show()
        }

        binding.exportJsonButton.setOnClickListener {
            val profile = readProfileFromUi()
            profileStore.save(profile)
            val file = profileStore.exportToFile(profile)
            val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
            cm.setPrimaryClip(ClipData.newPlainText("OpenTabletArtist Profile", profile.toJson()))
            Toast.makeText(this, "Copied JSON & saved ${file.name}", Toast.LENGTH_LONG).show()
        }
    }

    private fun applyCurvePreset(softness: Float, inMin: Float, inMax: Float, outMax: Float, cut: Boolean) {
        suppressingChanges {
            binding.softnessSeekBar.progress = ((softness + 0.9f) * 100f).roundToInt().coerceIn(0, 180)
            binding.inputMinSeekBar.progress = (inMin * 100f).roundToInt().coerceIn(0, 95)
            binding.inputMaxSeekBar.progress = ((inMax - 0.05f) * 100f).roundToInt().coerceIn(0, 95)
            binding.outputMaxSeekBar.progress = (outMax * 100f).roundToInt().coerceIn(5, 100)
            binding.cutBelowMinCheckBox.isChecked = cut
        }
        updateCurvePreview()
        saveLive()
    }

    private fun resolveEffectiveModel(): TabletModel {
        val sel = modelSelectors.getOrElse(binding.modelSpinner.selectedItemPosition) { TabletModel.Selector.AUTO }
        val state = TabletService.driverState.value
        return TabletModel.detect(state.firmwareName, state.maxX, sel)
    }

    private fun updateModelPreviewAndKeys() {
        val model = resolveEffectiveModel()
        binding.activeAreaPreview.tabletWidthMm = model.widthMm
        binding.activeAreaPreview.tabletHeightMm = model.heightMm
        binding.activeAreaPreview.keyCount = model.keyCount
        rebuildKeySpinners(model.keyCount, model.displayName)
        syncSeekBarsFromArea()
    }

    private fun syncAreaFromSeekBars() {
        val wFrac = (10 + binding.areaWidthSeekBar.progress) / 100f
        val hFrac = (10 + binding.areaHeightSeekBar.progress) / 100f
        val maxLeft = (1f - wFrac).coerceAtLeast(0f)
        val maxTop = (1f - hFrac).coerceAtLeast(0f)
        val lFrac = (binding.areaXSeekBar.progress / 100f) * maxLeft
        val tFrac = (binding.areaYSeekBar.progress / 100f) * maxTop
        currentArea = ActiveAreaConfig(lFrac, tFrac, wFrac, hFrac).sanitized()
        updateAreaLabels()
    }

    private fun syncSeekBarsFromArea() {
        val a = currentArea.sanitized()
        suppressingChanges {
            binding.areaWidthSeekBar.progress = ((a.widthFrac * 100f).roundToInt() - 10).coerceIn(0, 90)
            binding.areaHeightSeekBar.progress = ((a.heightFrac * 100f).roundToInt() - 10).coerceIn(0, 90)
            val maxLeft = (1f - a.widthFrac).coerceAtLeast(0.0001f)
            val maxTop = (1f - a.heightFrac).coerceAtLeast(0.0001f)
            binding.areaXSeekBar.progress = ((a.leftFrac / maxLeft) * 100f).roundToInt().coerceIn(0, 100)
            binding.areaYSeekBar.progress = ((a.topFrac / maxTop) * 100f).roundToInt().coerceIn(0, 100)
        }
        updateAreaLabels()
    }

    private fun updateAreaLabels() {
        val model = resolveEffectiveModel()
        val a = currentArea.sanitized()
        binding.activeAreaPreview.activeArea = a
        val wMm = a.widthMm(model.widthMm)
        val hMm = a.heightMm(model.heightMm)
        val lMm = a.leftMm(model.widthMm)
        val tMm = a.topMm(model.heightMm)
        binding.activeAreaSummary.text =
            "Active: %.1f × %.1f mm @ (X %.1f, Y %.1f mm)".format(wMm, hMm, lMm, tMm)
        binding.areaWidthLabel.text = "Width: ${(a.widthFrac * 100).roundToInt()}% (%.1f mm)".format(wMm)
        binding.areaHeightLabel.text = "Height: ${(a.heightFrac * 100).roundToInt()}% (%.1f mm)".format(hMm)
        binding.areaXLabel.text = "X Offset: %.1f mm".format(lMm)
        binding.areaYLabel.text = "Y Offset: %.1f mm".format(tMm)
    }

    private fun updateSensitivityLabel() {
        val sens = (25 + binding.sensitivitySeekBar.progress) / 100f
        binding.sensitivityLabel.text = "Relative Sensitivity: %.2f×".format(sens)
    }

    private fun updateMotionLabels() {
        val enabled = binding.motionTouchCheckBox.isChecked
        val speed = (25 + binding.motionSpeedSeekBar.progress) / 100f
        val glide = binding.motionGlideSeekBar.progress / 100f
        binding.motionSpeedSeekBar.isEnabled = enabled
        binding.motionGlideSeekBar.isEnabled = enabled
        binding.motionSpeedLabel.text = "Swipe Speed: %.2f×".format(speed)
        binding.motionGlideLabel.text = if (glide <= 0.05f) {
            "Phone Glide: Off"
        } else {
            val sec = MotionTouchEngine.estimatedGlideSeconds(glide.toDouble())
            "Phone Glide: %.2f× (~%.1fs coast)".format(glide, sec)
        }
    }

    private fun updateCurvePreview() {
        val softness = ((binding.softnessSeekBar.progress - 90) / 100.0).coerceIn(-0.9, 0.9)
        val inMin = (binding.inputMinSeekBar.progress / 100.0).coerceIn(0.0, 0.95)
        val inMax = ((5 + binding.inputMaxSeekBar.progress) / 100.0).coerceIn((inMin + 0.02).coerceAtMost(1.0), 1.0)
        val outMax = (binding.outputMaxSeekBar.progress / 100.0).coerceIn(0.05, 1.0)
        val cut = binding.cutBelowMinCheckBox.isChecked

        binding.softnessLabel.text = "Curve Softness: %+.2f (%s)".format(
            softness,
            when {
                softness > 0.05 -> "Lighter touch"
                softness < -0.05 -> "Heavier touch"
                else -> "Linear"
            }
        )
        binding.inputMinLabel.text = "Input Min (Activation): ${(inMin * 100).roundToInt()}%"
        binding.inputMaxLabel.text = "Input Max (Full Force): ${(inMax * 100).roundToInt()}%"
        binding.outputMaxLabel.text = "Output Max Ceiling: ${(outMax * 100).roundToInt()}%"
        binding.pressureSmoothLabel.text = "Pressure Smoothing: ${binding.pressureSmoothSeekBar.progress}%"
        binding.positionSmoothLabel.text = "Position Smoothing: ${binding.positionSmoothSeekBar.progress}%"

        binding.pressureCurvePreview.curveSettings = PressureCurveSettings(
            softness = softness,
            inputMin = inMin,
            inputMax = inMax,
            outputMin = 0.0,
            outputMax = outMax,
            cutBelowMin = cut
        )
    }

    private fun applyProfileToUi(profile: DeviceProfile) {
        suppressingChanges {
            val modelIdx = modelSelectors.indexOf(profile.modelSelector).coerceAtLeast(0)
            binding.modelSpinner.setSelection(modelIdx, false)

            val rotIdx = rotationOptions.indexOfFirst { it.first == profile.rotationDegrees }.coerceAtLeast(0)
            binding.rotationSpinner.setSelection(rotIdx, false)

            binding.pointerModeSpinner.setSelection(pointerModes.indexOf(profile.pointerMode).coerceAtLeast(0), false)
            binding.sensitivitySeekBar.progress = ((profile.pointerSensitivity * 100f).roundToInt() - 25).coerceIn(0, 275)
            updateSensitivityLabel()

            binding.invertKeysCheckBox.isChecked = profile.invertKeyOrder
            binding.autoStartCheckBox.isChecked = profile.autoStartOnUsbAttach

            currentArea = profile.toActiveArea()
            binding.activeAreaPreview.rotationDegrees = profile.rotationDegrees
            updateModelPreviewAndKeys()

            binding.penB1Spinner.setSelection(
                allPresets.indexOfFirst { it.id == profile.penB1Action }.coerceAtLeast(0),
                false
            )
            binding.penB2Spinner.setSelection(
                allPresets.indexOfFirst { it.id == profile.penB2Action }.coerceAtLeast(0),
                false
            )

            binding.touchStripSpinner.setSelection(
                stripModes.indexOf(profile.touchStripMode).coerceAtLeast(0),
                false
            )
            binding.motionTouchCheckBox.isChecked = profile.enableMotionTouch
            binding.motionSpeedSeekBar.progress = ((profile.motionTouchSpeed * 100f).roundToInt() - 25).coerceIn(0, 475)
            binding.motionGlideSeekBar.progress = (profile.motionTouchGlide * 100f).roundToInt().coerceIn(0, 400)
            updateMotionLabels()

            binding.softnessSeekBar.progress = ((profile.pressureSoftness + 0.9f) * 100f).roundToInt().coerceIn(0, 180)
            binding.inputMinSeekBar.progress = (profile.pressureInputMin * 100f).roundToInt().coerceIn(0, 95)
            binding.inputMaxSeekBar.progress = ((profile.pressureInputMax - 0.05f) * 100f).roundToInt().coerceIn(0, 95)
            binding.outputMaxSeekBar.progress = (profile.pressureOutputMax * 100f).roundToInt().coerceIn(5, 100)
            binding.cutBelowMinCheckBox.isChecked = profile.pressureCutBelowMin
            binding.pressureSmoothSeekBar.progress = (profile.pressureSmoothing * 100f).roundToInt().coerceIn(0, 50)
            binding.positionSmoothSeekBar.progress = (profile.positionSmoothing * 100f).roundToInt().coerceIn(0, 25)
            updateCurvePreview()
        }
    }

    private fun readProfileFromUi(): DeviceProfile {
        val modelSel = modelSelectors.getOrElse(binding.modelSpinner.selectedItemPosition) { TabletModel.Selector.AUTO }
        val rotDeg = rotationOptions.getOrElse(binding.rotationSpinner.selectedItemPosition) { 0 to "" }.first
        val mode = pointerModes.getOrElse(binding.pointerModeSpinner.selectedItemPosition) { CoordinateMapper.Mode.ABSOLUTE }
        val sens = (25 + binding.sensitivitySeekBar.progress) / 100f
        val area = currentArea.sanitized()

        val softness = ((binding.softnessSeekBar.progress - 90) / 100f).coerceIn(-0.9f, 0.9f)
        val inMin = (binding.inputMinSeekBar.progress / 100f).coerceIn(0f, 0.95f)
        val inMax = ((5 + binding.inputMaxSeekBar.progress) / 100f).coerceIn((inMin + 0.02f).coerceAtMost(1f), 1f)
        val outMax = (binding.outputMaxSeekBar.progress / 100f).coerceIn(0.05f, 1f)

        val motionSpeed = (25 + binding.motionSpeedSeekBar.progress) / 100f
        val motionGlide = binding.motionGlideSeekBar.progress / 100f

        for ((k, sp) in keySpinners) {
            val pos = sp.selectedItemPosition
            if (pos in keyOnlyPresets.indices) {
                savedKeyValues[k] = keyOnlyPresets[pos].id
            }
        }

        val stripMode = stripModes.getOrElse(binding.touchStripSpinner.selectedItemPosition) {
            DeviceProfile.TouchStripMode.VERTICAL_SCROLL
        }
        val b1Action = allPresets.getOrElse(binding.penB1Spinner.selectedItemPosition) {
            DeviceProfile.ActionPreset.EYEDROPPER
        }.id
        val b2Action = allPresets.getOrElse(binding.penB2Spinner.selectedItemPosition) {
            DeviceProfile.ActionPreset.STYLUS_HOVER_RIGHT
        }.id

        return DeviceProfile(
            modelSelector = modelSel,
            pointerMode = mode,
            pointerSensitivity = sens,
            rotationDegrees = rotDeg,
            invertKeyOrder = binding.invertKeysCheckBox.isChecked,
            autoStartOnUsbAttach = binding.autoStartCheckBox.isChecked,
            areaLeftFrac = area.leftFrac,
            areaTopFrac = area.topFrac,
            areaWidthFrac = area.widthFrac,
            areaHeightFrac = area.heightFrac,
            pressureSoftness = softness,
            pressureInputMin = inMin,
            pressureInputMax = inMax,
            pressureOutputMin = 0f,
            pressureOutputMax = outMax,
            pressureCutBelowMin = binding.cutBelowMinCheckBox.isChecked,
            pressureSmoothing = binding.pressureSmoothSeekBar.progress / 100f,
            positionSmoothing = binding.positionSmoothSeekBar.progress / 100f,
            touchStripMode = stripMode,
            enableMotionTouch = binding.motionTouchCheckBox.isChecked,
            motionTouchSpeed = motionSpeed,
            motionTouchGlide = motionGlide,
            penB1Action = b1Action,
            penB2Action = b2Action,
            keyBindings = LinkedHashMap(savedKeyValues)
        )
    }

    private fun saveLive() {
        profileStore.save(readProfileFromUi())
    }
}
