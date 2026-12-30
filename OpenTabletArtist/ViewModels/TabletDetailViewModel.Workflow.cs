using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;

namespace OpenTabletArtist.ViewModels;

// The artist-workflow additions to the tablet page: left-handed mode, and touch-strip mode cycling. Kept
// in a file of their own because each is one feature laid across several of the tabs the main file
// groups by, not a tab's worth of state.
public partial class TabletDetailViewModel
{
    // ── Left-handed mode ─────────────────────────────────────────────────────────────────────────
    // One switch for turning the tablet round: the active area turns 180°, and (optional) the touch
    // strip's directions trade places. Express key order is now completely independent and lives on
    // the Buttons tab (ReverseAuxButtonsOrderCommand). The rules are in LeftHandedFlip.

    /// <summary>Where "also invert the touch strip" is remembered.</summary>
    public const string LeftHandedInvertStripKey = "LeftHanded:InvertStrip";

    private bool _suppressLeftHandedApply;
    private bool _leftHandedFlippedRotation = true;

    /// <summary>Left-handed mode is on for this tablet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditLeftHandedOptions), nameof(LeftHandedOptionsHint),
        nameof(ShowLeftHanded180Warning), nameof(LeftHanded180WarningText))]
    private bool _leftHanded;

    public string LeftHandedOptionsHint => LeftHanded
        ? "Active — toggle this live. Turn Left-handed mode off to undo active changes."
        : "Optional with Left-handed mode (reverse order is on the Buttons and Pen › Buttons tabs):";

    /// <summary>Show a warning when the tablet is already at 180° (either before enabling Left-handed mode,
    /// or after enabling it from 180° without flipping back to None).</summary>
    public bool ShowLeftHanded180Warning =>
        Mapping.TabletRotation == 180 && (!LeftHanded || !_leftHandedFlippedRotation);

    public string LeftHanded180WarningText => LeftHanded
        ? "Rotation was already 180°, so Left-handed mode kept 180° instead of resetting to None. Reverse order for express keys and pen buttons are on their respective tabs (Tablet › Buttons and Pen › Buttons)."
        : "Rotation is already set to 180°. Turning Left-handed mode on will keep 180° instead of resetting to None. Reverse order for express keys and pen buttons are on their respective tabs (Tablet › Buttons and Pen › Buttons).";

    /// <summary>Swap Slide Up and Slide Down with the area. Toggleable before or during Left-handed mode.</summary>
    [ObservableProperty] private bool _leftHandedInvertStrip = true;

    /// <summary>True while a flip is being applied; the switch is unavailable until it lands, for the
    /// reason the rotation dropdown is (see <see cref="RotationApplyRunning"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleLeftHanded), nameof(CanEditLeftHandedOptions))]
    private bool _leftHandedApplyRunning;

    /// <summary>Whether the switch can be used: this host can edit, the tablet has an area to turn, and
    /// no flip is in flight.</summary>
    public bool CanToggleLeftHanded =>
        _applyAction != null && _profile.AbsoluteModeSettings?.Tablet != null && !LeftHandedApplyRunning;

    /// <summary>The strip option can be changed anytime (except while a flip is running or on a read-only
    /// host while Left-handed mode is active). Toggling it while Left-handed mode is on applies or undoes
    /// it immediately and updates the recorded flip state.</summary>
    public bool CanEditLeftHandedOptions => !LeftHandedApplyRunning && (!LeftHanded || _applyAction != null);

    partial void OnLeftHandedInvertStripChanged(bool value)
    {
        if (_suppressLeftHandedApply) return;
        _writePreference(LeftHandedInvertStripKey, value ? "true" : "false");
        if (LeftHanded) _ = ToggleLeftHandedStripAsync(value);
    }

    partial void OnLeftHandedChanged(bool value)
    {
        if (_suppressLeftHandedApply) return;
        _ = SetLeftHandedAsync(value);
    }

    /// <summary>
    /// Bring the switch into line with the profile. The mode is on only while the profile still has the
    /// rotation the flip left it with; a preset loaded since, or a rotation chosen by hand, means the
    /// tablet is no longer in the state "off" would undo, so the record is dropped and the switch reads
    /// off. Called whenever the area is refreshed.
    /// </summary>
    private void RefreshLeftHanded()
    {
        var key = LeftHandedFlip.StateKey(_profile.Tablet);
        var state = LeftHandedFlip.ParseState(_readPreference(key));
        if (state is not null && state.Rotation != Mapping.TabletRotation)
        {
            _writePreference(key, "");
            state = null;
        }

        _suppressLeftHandedApply = true;
        _leftHandedFlippedRotation = state?.RotationFlipped ?? true;
        LeftHanded = state is not null;
        // While the mode is on the box shows what is currently applied; otherwise, what it will do next.
        LeftHandedInvertStrip = state?.StripInverted ?? _readPreference(LeftHandedInvertStripKey) != "false";
        _suppressLeftHandedApply = false;
        OnPropertyChanged(nameof(CanToggleLeftHanded));
        OnPropertyChanged(nameof(CanEditLeftHandedOptions));
        OnPropertyChanged(nameof(ShowLeftHanded180Warning));
        OnPropertyChanged(nameof(LeftHanded180WarningText));
    }

    private async Task SetLeftHandedAsync(bool on)
    {
        var area = _profile.AbsoluteModeSettings?.Tablet;
        if (_applyAction == null || area == null || LeftHandedApplyRunning)
        {
            RefreshLeftHanded(); // put the switch back where the profile says it is
            return;
        }

        var key = LeftHandedFlip.StateKey(_profile.Tablet);
        // Off undoes what is recorded (including legacy KeysReversed records); on keeps 180° if already
        // set, otherwise flips 180°, and never touches express keys.
        var recorded = LeftHandedFlip.ParseState(_readPreference(key));
        bool rotateArea = on
            ? LeftHandedFlip.ShouldFlipOnEnable(area.Rotation)
            : recorded?.RotationFlipped ?? true;
        bool keys = !on && (recorded?.KeysReversed ?? false);
        bool strip = on ? LeftHandedInvertStrip : recorded?.StripInverted ?? false;
        int targetRotation = rotateArea ? LeftHandedFlip.Flipped(area.Rotation) : LeftHandedFlip.Normalize(area.Rotation);

        LeftHandedApplyRunning = true;
        try
        {
            // Written before the apply: the refresh that follows it reads this to decide what the switch
            // shows, and checks it against the rotation the apply leaves behind.
            _writePreference(key, on
                ? LeftHandedFlip.FormatState(new LeftHandedFlip.State(targetRotation, KeysReversed: false, strip, rotateArea))
                : "");

            if (rotateArea || keys || strip)
            {
                // Buttons or a strip that are switched off keep their bindings in a stash, with empty ones in
                // the profile. Flipping the empties would do nothing; the stash is what comes back later.
                if (keys && !AuxButtonsEnabled) FlipStash<PluginSettingStoreCollection>(AuxBackupKey, LeftHandedFlip.ReverseKeys);
                if (strip && !WheelEnabled) FlipStash<List<WheelBindingSettings>>(WheelBindings.BackupKey, LeftHandedFlip.InvertStrips);

                var digitizer = _deviceData?.GetTabletDigitizer(_profile.Tablet ?? "") ?? _tabletDigitizer;
                await ApplySettingsChange(p => LeftHandedFlip.Apply(p, digitizer, keys, strip, rotateArea));
            }
            ActionHud.Show(on
                ? (rotateArea
                    ? "Left-handed mode on"
                    : "Left-handed mode on — kept 180° rotation. Reverse order is on the Buttons / Pen › Buttons tabs.")
                : "Left-handed mode off");
        }
        finally
        {
            LeftHandedApplyRunning = false;
            RefreshLeftHanded();
        }
    }

    private async Task ToggleLeftHandedStripAsync(bool value)
    {
        var area = _profile.AbsoluteModeSettings?.Tablet;
        var key = LeftHandedFlip.StateKey(_profile.Tablet);
        var recorded = LeftHandedFlip.ParseState(_readPreference(key));
        if (_applyAction == null || area == null || recorded == null || LeftHandedApplyRunning)
        {
            RefreshLeftHanded();
            return;
        }

        if (recorded.StripInverted == value)
        {
            RefreshLeftHanded();
            return;
        }

        LeftHandedApplyRunning = true;
        try
        {
            _writePreference(key, LeftHandedFlip.FormatState(recorded with { StripInverted = value }));

            if (!WheelEnabled) FlipStash<List<WheelBindingSettings>>(WheelBindings.BackupKey, LeftHandedFlip.InvertStrips);

            var digitizer = _deviceData?.GetTabletDigitizer(_profile.Tablet ?? "") ?? _tabletDigitizer;
            await ApplySettingsChange(p => LeftHandedFlip.Apply(p, digitizer, reverseKeys: false, invertStrip: true, rotateArea: false));
            ActionHud.Show(value ? "Touch strip inverted" : "Touch strip restored");
        }
        finally
        {
            LeftHandedApplyRunning = false;
            RefreshLeftHanded();
        }
    }

    private void FlipStash<T>(string preferenceKey, Action<T> flip) where T : class
    {
        var stored = _readPreference(preferenceKey);
        if (string.IsNullOrEmpty(stored)) return;
        try
        {
            if (JsonConvert.DeserializeObject<T>(stored) is not { } stash) return;
            flip(stash);
            _writePreference(preferenceKey, JsonConvert.SerializeObject(stash));
        }
        catch { /* a corrupt stash is left as it is; the enable toggle already copes with one */ }
    }

    // ── Touch-strip mode cycling ─────────────────────────────────────────────────────────────────
    // A global shortcut steps the strip through its modes (TouchStripModeService). This is the Touch
    // Strip tab's side of it: which modes are in the cycle, what the shortcut is, and putting that
    // shortcut on a tablet button so one press of the button changes mode.

    private ITouchStripCycle? _touchStripCycle;

    /// <summary>The "cycle touch strip mode" shortcut. Set by the shell after construction; without it
    /// (the tray dialog, tests) the tab shows no cycling section.</summary>
    public ITouchStripCycle? TouchStripCycle
    {
        get => _touchStripCycle;
        set
        {
            if (ReferenceEquals(_touchStripCycle, value)) return;
            if (_touchStripCycle != null) _touchStripCycle.Changed -= OnTouchStripCycleChanged;
            _touchStripCycle = value;
            if (_touchStripCycle != null) _touchStripCycle.Changed += OnTouchStripCycleChanged;
            RefreshTouchStripCycle();
        }
    }

    private void OnTouchStripCycleChanged() => NotifyTouchStripCycleShortcut();

    /// <summary>Show the cycling section: there is a strip, a shortcut to drive it, and this host can edit.</summary>
    public bool ShowTouchStripCycle => HasWheels && _touchStripCycle != null && _applyAction != null;

    /// <summary>The shortcut as text, or empty when none is set.</summary>
    public string TouchStripCycleShortcut => _touchStripCycle?.Chord?.Display ?? "";

    public bool HasTouchStripCycleShortcut => TouchStripCycleShortcut.Length > 0;

    /// <summary>What the last "put it on a button" did, or why it could not.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTouchStripCycleStatus))]
    private string _touchStripCycleStatus = "";

    public bool HasTouchStripCycleStatus => TouchStripCycleStatus.Length > 0;

    /// <summary>The modes of the strip's chosen application, each with its "in the cycle" tick.</summary>
    [ObservableProperty] private IReadOnlyList<TouchStripCycleModeOption> _touchStripCycleModes = [];

    /// <summary>The buttons the shortcut can be put on: every express key, then every pen button.</summary>
    [ObservableProperty] private IReadOnlyList<TouchStripCycleTriggerOption> _touchStripCycleTriggers = [];

    private void NotifyTouchStripCycleShortcut()
    {
        OnPropertyChanged(nameof(TouchStripCycleShortcut));
        OnPropertyChanged(nameof(HasTouchStripCycleShortcut));
    }

    /// <summary>The application whose modes the first strip cycles: the one chosen on this tab, else the
    /// one its bindings look like, else the first in the catalog. The service resolves it the same way.</summary>
    private ScrollAppProfile TouchStripCycleApp()
    {
        const int wheelIndex = 0;
        var chosen = _selectedWheelAppKeys.TryGetValue(wheelIndex, out var cached)
            ? cached
            : _readPreference(TouchStripModes.AppKey(_profile.Tablet, wheelIndex));
        if (AppScrollPresets.FindApp(chosen) is { } app) return app;

        var wheels = _profile.BindingSettings.WheelBindings;
        if (wheels.Count > 0)
        {
            var down = AuxKeyBinding.ReadBinding(wheels[wheelIndex].CounterClockwiseRotation) ?? AuxBinding.Unbound;
            var up = AuxKeyBinding.ReadBinding(wheels[wheelIndex].ClockwiseRotation) ?? AuxBinding.Unbound;
            if (AppScrollPresets.FindApp(AppScrollPresets.DetectAppKey(down, up)) is { } detected) return detected;
        }
        return AppScrollPresets.Apps[0];
    }

    /// <summary>Rebuild the cycling section. Called when the strips are rebuilt and when the strip's
    /// application changes.</summary>
    private void RefreshTouchStripCycle()
    {
        OnPropertyChanged(nameof(ShowTouchStripCycle));
        NotifyTouchStripCycleShortcut();
        if (!ShowTouchStripCycle)
        {
            TouchStripCycleModes = [];
            TouchStripCycleTriggers = [];
            return;
        }

        var app = TouchStripCycleApp();
        var stored = _readPreference(TouchStripModes.IncludedKey(_profile.Tablet, 0));
        TouchStripCycleModes = app.WheelPairs
            .Select(p => new TouchStripCycleModeOption(p.Id, p.Title, p.Summary,
                TouchStripModes.IsIncluded(app, stored, p.Id), OnTouchStripCycleModeToggled))
            .ToList();

        var triggers = new List<TouchStripCycleTriggerOption>();
        for (int i = 1; i <= _profile.BindingSettings.AuxButtons.Count; i++)
            triggers.Add(new TouchStripCycleTriggerOption($"Express key B{i}", isPenButton: false, i,
                BindTouchStripCycleTriggerCommand));
        for (int i = 1; i <= _profile.BindingSettings.PenButtons.Count; i++)
            triggers.Add(new TouchStripCycleTriggerOption($"Pen button {i}", isPenButton: true, i,
                BindTouchStripCycleTriggerCommand));
        TouchStripCycleTriggers = triggers;
    }

    private void OnTouchStripCycleModeToggled()
    {
        // Stored as the ticked ids. Unticking everything stores nothing, which reads back as the default
        // three, and the list is rebuilt so the ticks say so.
        var ticked = TouchStripCycleModes.Where(m => m.InCycle).Select(m => m.Id).ToList();
        _writePreference(TouchStripModes.IncludedKey(_profile.Tablet, 0), string.Join(",", ticked));
        if (ticked.Count == 0) RefreshTouchStripCycle();
    }

    [RelayCommand]
    private async Task AssignTouchStripCycleShortcut()
    {
        if (_touchStripCycle == null) return;
        await _touchStripCycle.AssignShortcutAsync();
        TouchStripCycleStatus = "";
        NotifyTouchStripCycleShortcut();
    }

    [RelayCommand]
    private void ClearTouchStripCycleShortcut()
    {
        _touchStripCycle?.ClearShortcut();
        TouchStripCycleStatus = "";
        NotifyTouchStripCycleShortcut();
    }

    /// <summary>Make a tablet button press the cycle shortcut, assigning a default shortcut first if
    /// there is none. This is the "one express key or pen button cycles the strip" path in one click.</summary>
    [RelayCommand]
    private async Task BindTouchStripCycleTrigger(TouchStripCycleTriggerOption? trigger)
    {
        if (trigger == null || _touchStripCycle == null) return;

        var chord = _touchStripCycle.EnsureShortcut();
        NotifyTouchStripCycleShortcut();
        if (chord == null)
        {
            TouchStripCycleStatus = "Couldn't register a shortcut for cycling. Set one yourself first.";
            return;
        }
        if (chord.AsButtonCombo() is not { } combo)
        {
            TouchStripCycleStatus =
                $"A tablet button can't press {chord.Display}. Use Ctrl, Alt or Shift with a letter, a digit or F1–F12.";
            return;
        }
        if (!trigger.IsPenButton && !AuxButtonsEnabled)
        {
            TouchStripCycleStatus = "Express keys are switched off. Switch them on first.";
            return;
        }

        var binding = new AuxBinding(AuxKind.Keyboard, combo, AuxKeyBinding.None, AuxKeyBinding.None);
        if (trigger.IsPenButton) await ApplyPenButtonAsync(trigger.Index, AuxKeyBinding.MakeBinding(binding));
        else await ApplyAuxBindingAsync(trigger.Index, binding);
        TouchStripCycleStatus = $"{trigger.Label} now cycles the touch strip ({chord.Display}).";
    }
}

/// <summary>One mode on the Touch Strip tab's cycle list.</summary>
public sealed partial class TouchStripCycleModeOption : ObservableObject
{
    private readonly Action _changed;

    public TouchStripCycleModeOption(string id, string title, string summary, bool inCycle, Action changed)
    {
        Id = id;
        Title = title;
        Summary = summary;
        _inCycle = inCycle;
        _changed = changed;
    }

    public string Id { get; }
    public string Title { get; }
    public string Summary { get; }

    /// <summary>Whether the cycle shortcut stops on this mode.</summary>
    [ObservableProperty] private bool _inCycle;

    partial void OnInCycleChanged(bool value) => _changed();
}

/// <summary>One button the cycle shortcut can be put on. Carries its own command because it is shown in
/// a flyout, which is outside the page's visual tree (the wheel rows are bound the same way).</summary>
public sealed class TouchStripCycleTriggerOption
{
    public TouchStripCycleTriggerOption(string label, bool isPenButton, int index,
        IAsyncRelayCommand<TouchStripCycleTriggerOption?> bindCommand)
    {
        Label = label;
        IsPenButton = isPenButton;
        Index = index;
        BindCommand = bindCommand;
    }

    public string Label { get; }
    public bool IsPenButton { get; }
    /// <summary>One-based, as the tabs number their buttons.</summary>
    public int Index { get; }
    public IAsyncRelayCommand<TouchStripCycleTriggerOption?> BindCommand { get; }
}
