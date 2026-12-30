using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input;
using Newtonsoft.Json;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OtdInterop;
using OtdInterop.Tests;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>Left-handed mode and touch-strip mode cycling as the tablet page drives them.</summary>
public class TabletDetailWorkflowTests
{
    private const string Tablet = "Huion RTM-500";

    private static AuxBinding Key(string key) =>
        new(AuxKind.Keyboard, new AuxCombo(false, false, false, key), AuxKeyBinding.None, AuxKeyBinding.None);

    private static string? KeyOf(PluginSettingStore? store) =>
        store is null ? null : AuxKeyBinding.ReadBinding(store)?.Combo.Key;

    private sealed class Fixture
    {
        public required TabletDetailViewModel Vm;
        public required Profile Profile;
        public required Dictionary<string, string> Prefs;
        public int Applies;
        public string?[] Keys => Profile.BindingSettings.AuxButtons.Select(KeyOf).ToArray();
        public WheelBindingSettings Strip => Profile.BindingSettings.WheelBindings[0];
    }

    private static Fixture Open(Dictionary<string, string>? prefs = null, float rotation = 0, bool editable = true)
    {
        var bindings = new BindingSettings();
        foreach (var key in new[] { "A", "B", "C", "D" }) bindings.AuxButtons.Add(AuxKeyBinding.MakeBinding(Key(key)));
        bindings.PenButtons.Add(null);
        bindings.PenButtons.Add(null);
        bindings.WheelBindings.Add(new WheelBindingSettings
        {
            CounterClockwiseRotation = AuxKeyBinding.MakeBinding(Key("RightBracket")), // slide down
            ClockwiseRotation = AuxKeyBinding.MakeBinding(Key("LeftBracket")),         // slide up
        });
        var profile = new Profile
        {
            Tablet = Tablet,
            OutputMode = TestOtd.Output(),
            BindingSettings = bindings,
            AbsoluteModeSettings = new AbsoluteModeSettings
            {
                Display = new AreaSettings(),
                Tablet = new AreaSettings { Width = 160, Height = 100, X = 80, Y = 50, Rotation = rotation },
            },
        };
        var settings = new Settings { Profiles = new ProfileCollection { profile } };

        // The editor reads its preferences while it is being built, so they exist first.
        Fixture? fixture = null;
        var store = prefs ?? new Dictionary<string, string>();
        var vm = new TabletDetailViewModel(profile, settings,
            applyAction: editable
                ? _ => { fixture!.Applies++; return Task.FromResult(SettingsApplyOutcome.Live); }
        : null,
            refreshAction: () => Task.FromResult<(Settings?, Profile?)>((settings, profile)),
            tabletDigitizer: (160f, 100f),
            readPreference: key => store.GetValueOrDefault(key),
            writePreference: (key, value) => store[key] = value);
        fixture = new Fixture { Vm = vm, Profile = profile, Prefs = store };
        return fixture;
    }

    // ── Left-handed mode ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void SwitchingOn_TurnsTheArea_NeverReversesKeys_AndInvertsTheStrip()
    {
        var f = Open();
        Assert.False(f.Vm.LeftHanded);
        Assert.True(f.Vm.CanToggleLeftHanded);

        f.Vm.LeftHanded = true;

        Assert.Equal(180, f.Profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.Equal(new[] { "A", "B", "C", "D" }, f.Keys);
        Assert.Equal("LeftBracket", KeyOf(f.Strip.CounterClockwiseRotation));
        Assert.Equal("RightBracket", KeyOf(f.Strip.ClockwiseRotation));
        Assert.Equal(1, f.Applies);
        Assert.True(f.Vm.LeftHanded);
        Assert.Equal("180|0|1", f.Prefs[LeftHandedFlip.StateKey(Tablet)]);
    }

    [Fact]
    public void SwitchingOn_From180_Keeps180_InsteadOfFlippingToNone()
    {
        var f = Open(rotation: 180);
        Assert.True(f.Vm.ShowLeftHanded180Warning);
        Assert.Contains("respective tabs", f.Vm.LeftHanded180WarningText);
        Assert.Contains("Buttons", f.Vm.LeftHanded180WarningText);

        f.Vm.LeftHanded = true;

        Assert.Equal(180, f.Profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.True(f.Vm.LeftHanded);
        Assert.True(f.Vm.ShowLeftHanded180Warning);
        Assert.Contains("kept 180°", f.Vm.LeftHanded180WarningText);
        Assert.Contains("respective tabs", f.Vm.LeftHanded180WarningText);
        Assert.Equal("180|0|1|0", f.Prefs[LeftHandedFlip.StateKey(Tablet)]);

        f.Vm.LeftHanded = false;

        Assert.Equal(180, f.Profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.False(f.Vm.LeftHanded);
        Assert.True(f.Vm.ShowLeftHanded180Warning);
        Assert.Equal("", f.Prefs[LeftHandedFlip.StateKey(Tablet)]);
    }

    [Fact]
    public void SwitchingOff_PutsEverythingBack()
    {
        var f = Open();
        f.Vm.LeftHanded = true;

        f.Vm.LeftHanded = false;

        Assert.Equal(0, f.Profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.Equal(new[] { "A", "B", "C", "D" }, f.Keys);
        Assert.Equal("RightBracket", KeyOf(f.Strip.CounterClockwiseRotation));
        Assert.False(f.Vm.LeftHanded);
        Assert.Equal("", f.Prefs[LeftHandedFlip.StateKey(Tablet)]);
    }

    [Fact]
    public void SwitchingOff_StillRestoresLegacyReversedKeys()
    {
        var f = Open(new() { [LeftHandedFlip.StateKey(Tablet)] = "180|1|0" }, rotation: 180);
        LeftHandedFlip.ReverseKeys(f.Profile.BindingSettings.AuxButtons);
        Assert.Equal(new[] { "D", "C", "B", "A" }, f.Keys);

        f.Vm.LeftHanded = false;

        Assert.Equal(0, f.Profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.Equal(new[] { "A", "B", "C", "D" }, f.Keys);
        Assert.Equal("", f.Prefs[LeftHandedFlip.StateKey(Tablet)]);
    }

    [Fact]
    public void StripOption_DecidesWhatIsFlipped_AndIsRemembered()
    {
        var f = Open();
        f.Vm.LeftHandedInvertStrip = false;

        f.Vm.LeftHanded = true;

        Assert.Equal(180, f.Profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.Equal(new[] { "A", "B", "C", "D" }, f.Keys);
        Assert.Equal("RightBracket", KeyOf(f.Strip.CounterClockwiseRotation));
        Assert.Equal("false", f.Prefs[TabletDetailViewModel.LeftHandedInvertStripKey]);
    }

    /// <summary>The touch strip option can be toggled live while Left-handed mode is on, updating the
    /// recorded state so switching the mode off restores the original profile.</summary>
    [Fact]
    public void StripOption_CanBeToggledLive_WhileLeftHandedModeIsOn()
    {
        var f = Open();
        f.Vm.LeftHandedInvertStrip = false;
        f.Vm.LeftHanded = true;
        Assert.True(f.Vm.CanEditLeftHandedOptions);
        Assert.Equal("RightBracket", KeyOf(f.Strip.CounterClockwiseRotation));

        f.Vm.LeftHandedInvertStrip = true;
        Assert.Equal("LeftBracket", KeyOf(f.Strip.CounterClockwiseRotation));
        Assert.Equal("180|0|1", f.Prefs[LeftHandedFlip.StateKey(Tablet)]);

        f.Vm.LeftHanded = false;
        Assert.Equal(0, f.Profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.Equal(new[] { "A", "B", "C", "D" }, f.Keys);
        Assert.Equal("RightBracket", KeyOf(f.Strip.CounterClockwiseRotation));
    }

    [Fact]
    public async Task ReverseAuxButtonsOrder_WorksAnytime_IndependentOfRotationAndLeftHanded()
    {
        var f = Open(rotation: 0);
        Assert.False(f.Vm.LeftHanded);
        Assert.True(f.Vm.CanReverseAuxButtons);
        Assert.Equal("Reverse order (B1 ↔ B4)", f.Vm.ReverseAuxButtonsLabel);
        Assert.Contains("B1 ↔ B4", f.Vm.ReverseAuxButtonsToolTip);
        Assert.Contains("B2 ↔ B3", f.Vm.ReverseAuxButtonsToolTip);

        await f.Vm.ReverseAuxButtonsOrderCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "D", "C", "B", "A" }, f.Keys);
        Assert.Equal(0, f.Profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.False(f.Vm.LeftHanded);

        await f.Vm.ReverseAuxButtonsOrderCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "A", "B", "C", "D" }, f.Keys);
    }

    [Fact]
    public async Task ReverseAuxButtonsOrder_KeepsSelectedPresetChipHighlighted_AndReversesText()
    {
        var f = Open(rotation: 0);
        var brushPicker = f.Vm.TabletButtonPresets.First(p => p.Preset.Id == "tab-krita-brush");

        await f.Vm.ApplyTabletButtonPresetCommand.ExecuteAsync(brushPicker);
        Assert.True(brushPicker.IsSelected);
        Assert.False(brushPicker.IsReversed);
        Assert.Equal("[ · ] · P · E", brushPicker.Summary);
        Assert.StartsWith("B1: Brush Smaller ([)", brushPicker.Description);

        await f.Vm.ReverseAuxButtonsOrderCommand.ExecuteAsync(null);
        Assert.True(brushPicker.IsSelected);
        Assert.True(brushPicker.IsReversed);
        Assert.Equal("E · P · ] · [", brushPicker.Summary);
        Assert.StartsWith("B1: Eraser (E)", brushPicker.Description);
        Assert.EndsWith("B4: Brush Smaller ([)", brushPicker.Description);

        await f.Vm.ReverseAuxButtonsOrderCommand.ExecuteAsync(null);
        Assert.True(brushPicker.IsSelected);
        Assert.False(brushPicker.IsReversed);
        Assert.Equal("[ · ] · P · E", brushPicker.Summary);
        Assert.StartsWith("B1: Brush Smaller ([)", brushPicker.Description);
    }

    [Fact]
    public async Task ReversePenButtonsOrder_KeepsSelectedPresetChipHighlighted_AndReversesText()
    {
        var f = Open(rotation: 0);
        Assert.True(f.Vm.CanReversePenButtons);
        Assert.Equal("Reverse order (B1 ↔ B2)", f.Vm.ReversePenButtonsLabel);

        var penPreset = f.Vm.PenButtonPresets.First(p => p.Preset.Id == "pen-krita-erase-color");
        await f.Vm.ApplyPenButtonPresetCommand.ExecuteAsync(penPreset);
        Assert.True(penPreset.IsSelected);
        Assert.False(penPreset.IsReversed);
        var forwardSummary = penPreset.Summary;
        var forwardDesc = penPreset.Description;

        await f.Vm.ReversePenButtonsOrderCommand.ExecuteAsync(null);
        Assert.True(penPreset.IsSelected);
        Assert.True(penPreset.IsReversed);
        Assert.NotEqual(forwardSummary, penPreset.Summary);
        Assert.NotEqual(forwardDesc, penPreset.Description);
        Assert.StartsWith("B1: ", penPreset.Summary);
        Assert.Contains("B2: ", penPreset.Summary);

        await f.Vm.ReversePenButtonsOrderCommand.ExecuteAsync(null);
        Assert.True(penPreset.IsSelected);
        Assert.False(penPreset.IsReversed);
        Assert.Equal(forwardSummary, penPreset.Summary);
        Assert.Equal(forwardDesc, penPreset.Description);
    }

    /// <summary>A preset loaded since, or a rotation chosen by hand: the tablet is no longer in the state
    /// "off" would undo, so the switch reads off and the record goes.</summary>
    [Fact]
    public void AStaleRecord_IsDropped_AndTheSwitchReadsOff()
    {
        var f = Open(new() { [LeftHandedFlip.StateKey(Tablet)] = "180|1|1" }, rotation: 90);

        Assert.False(f.Vm.LeftHanded);
        Assert.Equal("", f.Prefs[LeftHandedFlip.StateKey(Tablet)]);
        Assert.Equal(0, f.Applies);
    }

    /// <summary>Left-handed mode no longer touches express keys, even when switched off.</summary>
    [Fact]
    public void SwitchingOn_LeavesStashedKeysUntouched_WhenExpressKeysAreSwitchedOff()
    {
        var stash = new PluginSettingStoreCollection();
        foreach (var key in new[] { "A", "B", "C", "D" }) stash.Add(AuxKeyBinding.MakeBinding(Key(key)));
        var f = Open(new()
        {
            [$"AuxEnabled:{Tablet}"] = "false",
            [$"AuxBackup:{Tablet}"] = JsonConvert.SerializeObject(stash),
        });
        Assert.False(f.Vm.AuxButtonsEnabled);

        f.Vm.LeftHanded = true;

        var after = JsonConvert.DeserializeObject<PluginSettingStoreCollection>(f.Prefs[$"AuxBackup:{Tablet}"])!;
        Assert.Equal(new[] { "A", "B", "C", "D" }, after.Select(KeyOf));
    }

    [Fact]
    public void AReadOnlyHost_CannotSwitch()
    {
        var f = Open(editable: false);

        Assert.False(f.Vm.CanToggleLeftHanded);
        f.Vm.LeftHanded = true; // a binding that got through anyway

        Assert.False(f.Vm.LeftHanded);
        Assert.Equal(0, f.Profile.AbsoluteModeSettings.Tablet.Rotation);
    }

    // ── Touch-strip mode cycling ─────────────────────────────────────────────────────────────────

    [Fact]
    public void TheCyclingSection_NeedsAStripAndAShortcutService()
    {
        var f = Open();
        Assert.False(f.Vm.ShowTouchStripCycle); // no shortcut service: the tray dialog

        f.Vm.TouchStripCycle = new FakeTouchStripCycle();

        Assert.True(f.Vm.ShowTouchStripCycle);
        Assert.False(f.Vm.HasTouchStripCycleShortcut);
        // Every express key, then every pen button.
        Assert.Equal(
            ["Express key B1", "Express key B2", "Express key B3", "Express key B4", "Pen button 1", "Pen button 2"],
            f.Vm.TouchStripCycleTriggers.Select(t => t.Label));
    }

    [Fact]
    public void TheModeList_TicksTheDefaultThree_AndStoresTheArtistsChoice()
    {
        var f = Open(new() { [TouchStripModes.AppKey(Tablet, 0)] = "krita" });
        f.Vm.TouchStripCycle = new FakeTouchStripCycle();
        var krita = AppScrollPresets.FindApp("krita")!;

        Assert.Equal(krita.WheelPairs.Select(p => p.Title), f.Vm.TouchStripCycleModes.Select(m => m.Title));
        Assert.Equal(krita.WheelPairs.Take(3).Select(p => p.Id),
            f.Vm.TouchStripCycleModes.Where(m => m.InCycle).Select(m => m.Id));

        f.Vm.TouchStripCycleModes[1].InCycle = false; // drop Canvas Zoom
        f.Vm.TouchStripCycleModes[3].InCycle = true;  // add Brush Opacity

        Assert.Equal("krita-pair-brush,krita-pair-rotate,krita-pair-opacity",
            f.Prefs[TouchStripModes.IncludedKey(Tablet, 0)]);
    }

    /// <summary>An empty cycle would make the shortcut do nothing. Unticking the last mode brings the
    /// default three back, and the ticks show it.</summary>
    [Fact]
    public void UntickingEveryMode_BringsTheDefaultsBack()
    {
        var f = Open(new()
        {
            [TouchStripModes.AppKey(Tablet, 0)] = "krita",
            [TouchStripModes.IncludedKey(Tablet, 0)] = "krita-pair-zoom",
        });
        f.Vm.TouchStripCycle = new FakeTouchStripCycle();
        var only = Assert.Single(f.Vm.TouchStripCycleModes, m => m.InCycle);

        only.InCycle = false;

        Assert.Equal(3, f.Vm.TouchStripCycleModes.Count(m => m.InCycle));
    }

    /// <summary>The one-click path: a default shortcut is assigned, and the button is bound to press it.</summary>
    [Fact]
    public async Task PutOnAButton_AssignsAShortcut_AndBindsTheExpressKeyToIt()
    {
        var f = Open();
        var chord = new HotkeyChord(KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift, Avalonia.Input.Key.F12);
        f.Vm.TouchStripCycle = new FakeTouchStripCycle { Default = chord };

        await f.Vm.BindTouchStripCycleTriggerCommand.ExecuteAsync(f.Vm.TouchStripCycleTriggers[1]); // B2

        var bound = AuxKeyBinding.ReadBinding(f.Profile.BindingSettings.AuxButtons[1])!;
        Assert.Equal(new AuxCombo(Ctrl: true, Shift: true, Alt: true, "F12"), bound.Combo);
        Assert.Equal("A", f.Keys[0]); // the others are left alone
        Assert.True(f.Vm.HasTouchStripCycleShortcut);
        Assert.Contains("Express key B2 now cycles the touch strip", f.Vm.TouchStripCycleStatus);
        Assert.Equal(1, f.Applies);
    }

    [Fact]
    public async Task PutOnAButton_BindsAPenButtonToo()
    {
        var f = Open();
        f.Vm.TouchStripCycle = new FakeTouchStripCycle
        {
            Chord = new HotkeyChord(KeyModifiers.Control | KeyModifiers.Alt, Avalonia.Input.Key.T),
        };

        await f.Vm.BindTouchStripCycleTriggerCommand.ExecuteAsync(
            f.Vm.TouchStripCycleTriggers.Single(t => t.Label == "Pen button 2"));

        var bound = AuxKeyBinding.ReadBinding(f.Profile.BindingSettings.PenButtons[1])!;
        Assert.Equal(new AuxCombo(Ctrl: true, Shift: false, Alt: true, "T"), bound.Combo);
    }

    /// <summary>The daemon's keyboard binding has no Win/Cmd key, so a tablet button cannot press such a
    /// chord. Saying so beats binding something that silently does nothing.</summary>
    [Fact]
    public async Task PutOnAButton_SaysWhy_WhenAButtonCannotPressTheShortcut()
    {
        var f = Open();
        f.Vm.TouchStripCycle = new FakeTouchStripCycle
        {
            Chord = new HotkeyChord(KeyModifiers.Meta, Avalonia.Input.Key.T),
        };

        await f.Vm.BindTouchStripCycleTriggerCommand.ExecuteAsync(f.Vm.TouchStripCycleTriggers[0]);

        Assert.Equal("A", f.Keys[0]);
        Assert.Equal(0, f.Applies);
        Assert.Contains("can't press", f.Vm.TouchStripCycleStatus);
    }

    [Fact]
    public async Task PutOnAButton_SaysSo_WhenNoShortcutCouldBeRegistered()
    {
        var f = Open();
        f.Vm.TouchStripCycle = new FakeTouchStripCycle(); // no chord, and no default to fall back on

        await f.Vm.BindTouchStripCycleTriggerCommand.ExecuteAsync(f.Vm.TouchStripCycleTriggers[0]);

        Assert.Equal("A", f.Keys[0]);
        Assert.Contains("Couldn't register a shortcut", f.Vm.TouchStripCycleStatus);
    }

    [Fact]
    public async Task TheShortcut_CanBeAssignedAndCleared_FromTheTab()
    {
        var f = Open();
        var cycle = new FakeTouchStripCycle { Picked = new HotkeyChord(KeyModifiers.Control | KeyModifiers.Shift, Avalonia.Input.Key.F9) };
        f.Vm.TouchStripCycle = cycle;

        await f.Vm.AssignTouchStripCycleShortcutCommand.ExecuteAsync(null);
        Assert.Equal(cycle.Picked.Display, f.Vm.TouchStripCycleShortcut);

        f.Vm.ClearTouchStripCycleShortcutCommand.Execute(null);
        Assert.False(f.Vm.HasTouchStripCycleShortcut);
        Assert.Null(cycle.Chord);
    }

    [Fact]
    public async Task MotionBasedTouch_PersistsSettings_ThroughFlushAndDisableRoundtrip()
    {
        var f = Open();
        Assert.False(f.Strip.EnableMotionTouch);

        f.Vm.Wheels[0].MotionTouchEnabled = true;
        await Task.Yield();
        Assert.True(f.Strip.EnableMotionTouch);

        f.Vm.Wheels[0].MotionTouchSpeed = 2.75;
        f.Vm.Wheels[0].MotionTouchGlide = 2.5;
        Assert.True(f.Vm.HasPendingEdits);

        await f.Vm.FlushPendingEditsAsync();
        Assert.False(f.Vm.HasPendingEdits);
        Assert.Equal(2.75f, f.Strip.MotionTouchSpeed);
        Assert.Equal(2.5f, f.Strip.MotionTouchGlide);

        f.Vm.WheelEnabled = false;
        await Task.Yield();
        Assert.Equal(2.75, f.Vm.Wheels[0].MotionTouchSpeed);

        f.Vm.WheelEnabled = true;
        await Task.Yield();
        Assert.True(f.Strip.EnableMotionTouch);
        Assert.Equal(2.75f, f.Strip.MotionTouchSpeed);
        Assert.Equal(2.5f, f.Strip.MotionTouchGlide);
    }
}

/// <summary>Per-app switching as the Presets page drives it.</summary>
public class PresetsAutoSwitchTests
{
    private sealed class NoHotkeys : IProfileHotkeys
    {
        public HotkeyChord? GetChord(string snapshot) => null;
        public HotkeySetResult SetHotkey(string snapshot, HotkeyChord chord) => HotkeySetResult.Ok;
        public void ClearHotkey(string snapshot) { }
        public void Sync(IEnumerable<string> snapshotNames) { }
        public void RenameSnapshot(string oldName, string newName) { }
    }

    private static async Task<(PresetsViewModel Vm, FakeAppAutoSwitch Auto, FakeDialogService Dialogs, string Dir)>
        OpenAsync(FakeAppAutoSwitch? auto = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"otaautoswitch_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var store = new PresetStore(NullOtdLog.Instance);
        store.Save(new Settings(), Path.Combine(dir, "Painting.json"));
        store.Save(new Settings(), Path.Combine(dir, "Retouch.json"));
        var coordinator = new FakeSettingsCoordinator { CurrentSettings = new Settings() };
        var dialogs = new FakeDialogService();
        auto ??= new FakeAppAutoSwitch();
        var vm = new PresetsViewModel(store, coordinator, new FakeDeviceData(), dialogs, new NoHotkeys(),
            new ProfileSwitchService(coordinator, store, () => dir), auto)
        { PresetDirectory = dir };
        await vm.LoadAsync();
        return (vm, auto, dialogs, dir);
    }

    [Fact]
    public async Task LinkingAnApp_StoresIt_ShowsItOnTheRow_AndSwitchesTheFeatureOn()
    {
        var (vm, auto, dialogs, dir) = await OpenAsync();
        try
        {
            Assert.True(vm.AutoSwitchSupported);
            Assert.False(vm.AutoSwitchEnabled);
            dialogs.InputResult = "krita, Clip Studio Paint";

            await vm.EditAutoSwitchAppsCommand.ExecuteAsync("Painting");

            Assert.Equal(["krita", "Clip Studio Paint"], auto.AppsFor("Painting"));
            var row = vm.Presets.Single(p => p.Name == "Painting");
            Assert.True(row.HasAutoSwitchApps);
            Assert.Equal("krita, Clip Studio Paint", row.AutoSwitchApps);
            Assert.False(vm.Presets.Single(p => p.Name == "Retouch").HasAutoSwitchApps);
            Assert.True(vm.AutoSwitchEnabled); // linking an app is asking for the feature
            Assert.True(auto.Enabled);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task TheMasterSwitch_IsTheArtistsToTurnOff()
    {
        var auto = new FakeAppAutoSwitch { Enabled = true };
        var (vm, _, _, dir) = await OpenAsync(auto);
        try
        {
            Assert.True(vm.AutoSwitchEnabled);

            vm.AutoSwitchEnabled = false;

            Assert.False(auto.Enabled);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>The rules are tried in order, so a second preset claiming the same application would
    /// simply never load, with nothing on screen to say why.</summary>
    [Fact]
    public async Task AnAppAlreadyLinkedElsewhere_IsRefused_WithTheReason()
    {
        var auto = new FakeAppAutoSwitch();
        auto.SetApps("Retouch", ["Krita.exe"]);
        var (vm, _, dialogs, dir) = await OpenAsync(auto);
        try
        {
            dialogs.InputResult = "krita";

            await vm.EditAutoSwitchAppsCommand.ExecuteAsync("Painting");

            Assert.Empty(auto.AppsFor("Painting"));
            Assert.Contains(dialogs.Messages, m => m.Contains("Retouch"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task AnEmptyAnswerUnlinks_AndCancellingChangesNothing()
    {
        var auto = new FakeAppAutoSwitch();
        auto.SetApps("Painting", ["krita"]);
        var (vm, _, dialogs, dir) = await OpenAsync(auto);
        try
        {
            dialogs.InputResult = null; // cancelled
            await vm.EditAutoSwitchAppsCommand.ExecuteAsync("Painting");
            Assert.Equal(["krita"], auto.AppsFor("Painting"));

            dialogs.InputResult = "  ";
            await vm.EditAutoSwitchAppsCommand.ExecuteAsync("Painting");
            Assert.Empty(auto.AppsFor("Painting"));
            Assert.False(vm.Presets.Single(p => p.Name == "Painting").HasAutoSwitchApps);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>Where the focused application cannot be read, the page offers nothing it cannot do.</summary>
    [Fact]
    public async Task AnUnsupportedPlatform_ShowsNoAutoSwitchControls()
    {
        var (vm, _, _, dir) = await OpenAsync(new FakeAppAutoSwitch { IsSupported = false });
        try { Assert.False(vm.AutoSwitchSupported); }
        finally { Directory.Delete(dir, true); }
    }
}

public class HotkeysWorkflowTests
{
    private sealed class NoMonitorHotkey : IMonitorCycleHotkey
    {
        public HotkeyChord? GetChord() => null;
        public HotkeySetResult SetHotkey(HotkeyChord chord) => HotkeySetResult.Ok;
        public void ClearHotkey() { }
    }

    private sealed class NoProfileHotkeys : IProfileHotkeys
    {
        public HotkeyChord? GetChord(string snapshot) => null;
        public HotkeySetResult SetHotkey(string snapshot, HotkeyChord chord) => HotkeySetResult.Ok;
        public void ClearHotkey(string snapshot) { }
        public void Sync(IEnumerable<string> snapshotNames) { }
        public void RenameSnapshot(string oldName, string newName) { }
    }

    private static HotkeysViewModel Open(ITouchStripCycle? cycle = null,
        HotkeyAvailability availability = HotkeyAvailability.Available) =>
        new(new NoProfileHotkeys(), new NoMonitorHotkey(), new FakeDialogService(), new FakeDeviceData(), cycle, availability);

    [Fact]
    public void AvailabilityNote_IsSilentWhenHotkeysWork_AndSaysWhyWhenTheyDoNot()
    {
        Assert.False(Open().HasAvailabilityNote);

        var wayland = Open(availability: HotkeyAvailability.Limited);
        Assert.True(wayland.HasAvailabilityNote);
        Assert.Contains("Wayland", wayland.AvailabilityNote);

        Assert.Contains("can't be registered", Open(availability: HotkeyAvailability.Unavailable).AvailabilityNote);
    }

    [Fact]
    public async Task TheTouchStripShortcut_HasItsOwnRow_ThatFollowsChangesMadeOnTheTabletPage()
    {
        var cycle = new FakeTouchStripCycle();
        var vm = Open(cycle);
        await vm.LoadAsync();

        var row = Assert.Single(vm.Actions, a => a.Title == "Cycle touch strip mode");
        Assert.Equal("", row.ChordDisplay);

        cycle.Default = new HotkeyChord(KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift, Key.F12);
        cycle.EnsureShortcut(); // "Put on a button" on the tablet page assigned one

        Assert.Equal(cycle.Chord!.Display, vm.Actions.Single(a => a.Title == "Cycle touch strip mode").ChordDisplay);
    }

    [Fact]
    public async Task WithoutTheService_ThereIsNoTouchStripRow()
    {
        var vm = Open();
        await vm.LoadAsync();

        Assert.DoesNotContain(vm.Actions, a => a.Title == "Cycle touch strip mode");
    }
}

public class AutoSwitchAppsViewModelTests
{
    [Fact]
    public void PredefinedApps_ReflectInitialSelection_AndToggleCleanly()
    {
        var vm = new AutoSwitchAppsViewModel("Painting", "krita.exe");

        var krita = Assert.Single(vm.PredefinedApps, a => a.DisplayName == "Krita");
        var photoshop = Assert.Single(vm.PredefinedApps, a => a.DisplayName == "Photoshop");
        Assert.True(krita.IsSelected);
        Assert.False(photoshop.IsSelected);

        photoshop.ToggleCommand.Execute(photoshop);
        Assert.True(photoshop.IsSelected);
        Assert.Equal("krita.exe, Photoshop", vm.AppsText);

        krita.ToggleCommand.Execute(krita);
        Assert.False(krita.IsSelected);
        Assert.Equal("Photoshop", vm.AppsText);

        vm.ClearAppsCommand.Execute(null);
        Assert.Equal("", vm.AppsText);
        Assert.False(photoshop.IsSelected);
    }

    [Fact]
    public void LastOtherApp_AndOtherPresetConflicts_AreSurfaced()
    {
        var others = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["photoshop"] = "Retouch",
        };
        var vm = new AutoSwitchAppsViewModel("Painting", "", "obs64", others);

        Assert.True(vm.HasLastOtherApp);
        Assert.False(vm.IsLastOtherAppSelected);
        Assert.False(vm.HasConflict);

        vm.ToggleLastOtherAppCommand.Execute(null);
        Assert.True(vm.IsLastOtherAppSelected);
        Assert.Equal("obs64", vm.AppsText);

        var photoshop = Assert.Single(vm.PredefinedApps, a => a.DisplayName == "Photoshop");
        Assert.True(photoshop.IsClaimedElsewhere);
        Assert.Contains("Retouch", photoshop.ToolTipText);

        photoshop.ToggleCommand.Execute(photoshop);
        Assert.True(vm.HasConflict);
        Assert.Contains("Retouch", vm.ConflictText);
    }

    [Fact]
    public void SaveAndCancel_SetResult_AndRaiseClose()
    {
        var vm = new AutoSwitchAppsViewModel("Painting", "krita");
        int closed = 0;
        vm.CloseRequested += () => closed++;

        vm.CancelDialogCommand.Execute(null);
        Assert.Null(vm.Result);
        Assert.Equal(1, closed);

        vm.SaveCommand.Execute(null);
        Assert.Equal("krita", vm.Result);
        Assert.Equal(2, closed);
    }
}
