using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using Xunit;
using OtdInterop;

namespace OpenTabletArtist.Tests;

// Constructs TabletDetailViewModel, whose constructor calls DisplayEnumerator.Enumerate() — so it
// shares the global seam with DisplayEnumeratorSeamTests and must not run alongside it (#729).
[Collection(DisplayEnumeratorCollection.Name)]
public class TabletDetailViewModelTests
{
    private const string WinInkAbsolute = "VoiDPlugins.OutputMode.WinInkAbsoluteMode";

    private static Settings SettingsWith(string tablet) =>
        new() { Profiles = new ProfileCollection { new Profile { OutputMode = TestOtd.Output(), Tablet = tablet } } };

    private static Settings AbsoluteSettingsWith(string tablet)
    {
        var settings = SettingsWith(tablet);
        // Mirror how the VM builds an output-mode store: the (object,…) ctor sets Path to the type
        // name, so the actual mode path is assigned afterward (FromPath needs the plugin loaded).
        settings.Profiles.First().OutputMode = new PluginSettingStore(WinInkAbsolute) { Path = WinInkAbsolute };
        return settings;
    }

    // Two side-by-side displays, the second a pen display, standing in for whatever this machine has connected.
    private static readonly DisplayInfo[] TwoDisplays =
    [
        new(1, "Desk", 3840, 2160, 0, 0, IsPrimary: true),
        new(3, "Wacom DTH135", 1920, 1080, 3840, 0, IsPrimary: false),
    ];

    // Maps the profile to the whole of one of those displays, as picking it on the mapping tab does, and gives
    // the view model those displays.
    private static void MapToWholeDisplay(TabletDetailViewModel vm, Profile profile, DisplayInfo display)
    {
        var (cx, cy) = DisplayMappingApplier.MappedCenter(display, TwoDisplays);
        profile.AbsoluteModeSettings ??= new AbsoluteModeSettings { Display = new AreaSettings(), Tablet = new AreaSettings() };
        profile.AbsoluteModeSettings.Display = new AreaSettings { Width = display.Width, Height = display.Height, X = cx, Y = cy };
        vm.Mapping.Displays = TwoDisplays;
    }

    // Settings for tablet "T" carrying an absolute mapping of the given width, so two loads can be made
    // to differ (a stand-in for an external editor changing the mapping).
    private static Settings MappedSettings(string tablet, float width)
    {
        var settings = SettingsWith(tablet);
        settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings(),
            Tablet = new AreaSettings { Width = width, Height = 30, X = 25, Y = 15 },
        };
        return settings;
    }

    // Regression for #124: the dialog persists edits by mutating _profile then pushing _settings.
    // After an in-dialog Refresh, _settings must move to the reloaded settings the new _profile
    // lives in — otherwise edits push the stale pre-refresh settings object.
    [Fact]
    public async Task Refresh_ThenPersist_PushesReloadedSettings_NotStaleOne()
    {
        var original = SettingsWith("T");
        var reloaded = SettingsWith("T");
        Settings? pushed = null;

        var vm = new TabletDetailViewModel(
            original.Profiles.First(),
            original,
            applyAction: s => { pushed = s; return Task.FromResult(SettingsApplyOutcome.Live); },
            refreshAction: () => Task.FromResult<(Settings?, Profile?)>((reloaded, reloaded.Profiles.First())));

        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SelectMovementCommand.Execute("relative"); // any persist path goes through _settings

        Assert.Same(reloaded, pushed);
        Assert.Null(vm.RefreshWarning);
    }

    // Cursor review nit on #125: if the tablet is gone when Refresh runs (profile == null), the
    // dialog keeps the last-known settings, warns, and keeps persisting through them (no NRE/no-op
    // that silently writes elsewhere).
    [Fact]
    public async Task Refresh_ProfileGone_Warns_AndKeepsPersistingThroughOriginalSettings()
    {
        var original = SettingsWith("T");
        Settings? pushed = null;

        var vm = new TabletDetailViewModel(
            original.Profiles.First(),
            original,
            applyAction: s => { pushed = s; return Task.FromResult(SettingsApplyOutcome.Live); },
            refreshAction: () => Task.FromResult<(Settings?, Profile?)>((null, null)));

        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.False(string.IsNullOrEmpty(vm.RefreshWarning));

        vm.SelectMovementCommand.Execute("relative");
        Assert.Same(original, pushed);
    }

    // Picking a display now applies immediately (no Apply button) — selecting a monitor that isn't the
    // current mapping pushes the new mapping straight through, but opening the page doesn't (the initial,
    // programmatic selection is suppressed).
    [Fact]
    public void SelectingDisplay_AutoApplies()
    {
        var settings = SettingsWith("T");
        settings.Profiles.First().AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings { Width = 1000, Height = 1000, X = 500, Y = 500 }, // matches no display below
            Tablet = new AreaSettings { Width = 100, Height = 60, X = 50, Y = 30 },
        };
        Settings? pushed = null;
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: s => { pushed = s; return Task.FromResult(SettingsApplyOutcome.Live); });

        // A known monitor to pick (7 avoids any real display number the ctor may have pre-selected).
        vm.Mapping.Displays = new List<DisplayInfo> { new(7, "Main", 1920, 1080, 0, 0, true) };
        Assert.Null(pushed); // opening the page / setting displays didn't apply anything

        vm.Mapping.SelectedDisplayNumber = 7; // picking a display that isn't the current mapping
        Assert.Same(settings, pushed); // applied immediately, no separate Apply step
    }

    [Fact]
    public void SelectingDisplay_NoApplyAction_DoesNotThrow()
    {
        var settings = SettingsWith("T");
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings); // read-only (no apply)

        vm.Mapping.SelectedDisplayNumber = 999; // nothing to apply through — must be a no-op, not a crash
    }

    // #607: display-pick applies are serialized + coalesced (latest wins). If picks race while one apply is
    // in flight, only the in-flight one and the most-recently-picked display are applied — intermediate
    // picks are dropped, and the final mapping matches the last selection (not whichever RPC finished last).
    [Fact]
    public async Task RapidDisplayRepicks_CoalesceToLastSelection()
    {
        var settings = SettingsWith("T");
        var profile = settings.Profiles.First();
        profile.AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings { Width = 1000, Height = 1000, X = 500, Y = 500 }, // matches no display below
            Tablet = new AreaSettings { Width = 100, Height = 60, X = 50, Y = 30 },
        };
        // Numbers 5/6/7 avoid whatever real monitor the ctor's DisplayEnumerator pre-selected.
        var displays = new List<DisplayInfo>
        {
            new(5, "A", 1920, 1080, 0, 0, false),
            new(6, "B", 1920, 1080, 1920, 0, true),
            new(7, "C", 1920, 1080, 3840, 0, false),
        };

        var appliedTo = new List<int?>();
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var vm = new TabletDetailViewModel(profile, settings, applyAction: async _ =>
        {
            appliedTo.Add(DisplayMappingApplier.CurrentlyMapped(profile, displays)?.Number);
            if (Interlocked.Increment(ref calls) == 1) await hold.Task; // keep the first apply in flight
            return SettingsApplyOutcome.Live;
        });
        vm.Mapping.Displays = displays;

        vm.Mapping.SelectedDisplayNumber = 5; // in flight — blocks on `hold`
        vm.Mapping.SelectedDisplayNumber = 6; // queued behind the gate
        vm.Mapping.SelectedDisplayNumber = 7; // queued — supersedes 6

        hold.SetResult(); // release the in-flight apply; the gate drains
        for (int i = 0; i < 200 && Volatile.Read(ref calls) < 2; i++) await Task.Delay(10, TestContext.Current.CancellationToken);

        // Exactly the in-flight (5) and the last pick (7) applied; the middle pick (6) was coalesced away.
        Assert.Equal(new int?[] { 5, 7 }, appliedTo);
    }

    // #177: calibration needs an Absolute mode AND a live tablet. With absolute mode but the tablet
    // not (yet) connected, the calibration UI shows but the action is disabled, with a connect hint.
    [Fact]
    public void CanRunCalibration_RequiresAbsoluteMode_AndDetectedTablet()
    {
        var settings = AbsoluteSettingsWith("T");
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => false,
            onCalibrate: _ => Task.CompletedTask); // a host that can run calibration

        Assert.True(vm.CanCalibrate);                // absolute mode → section visible
        Assert.False(vm.CanRunCalibration);          // ...but not connected → button disabled
        Assert.True(vm.ShowConnectToCalibrateHint);
    }

    // #177: a tablet plugged in after the dialog opened must update the banner and enable calibration
    // live, without reopening — the View calls RefreshDetectionStatus() on the session's DataLoaded.
    [Fact]
    public void RefreshDetectionStatus_ReflectsLateConnect_LiveAndNotifies()
    {
        bool detected = false;
        var settings = AbsoluteSettingsWith("T");
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => detected,
            onCalibrate: _ => Task.CompletedTask); // a host that can run calibration
        MapToWholeDisplay(vm, settings.Profiles.First(), TwoDisplays[1]);

        Assert.False(vm.IsTabletDetected);
        Assert.False(vm.CanRunCalibration);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Tablet connects; the live re-check picks it up.
        detected = true;
        vm.RefreshDetectionStatus();

        Assert.True(vm.IsTabletDetected);
        Assert.Equal("Detected", vm.DetectionText);
        Assert.True(vm.CanRunCalibration);
        Assert.False(vm.ShowConnectToCalibrateHint);
        // The dependent gates re-notify so the button/hint update without reopening the dialog.
        Assert.Contains(nameof(vm.CanRunCalibration), changed);
        Assert.Contains(nameof(vm.ShowConnectToCalibrateHint), changed);
    }

    // Regression: the digitizer specs can arrive after the (cached) VM was created — e.g. when a tablet
    // reconnects. The active area must recover on the next DataLoaded, not stay stuck on "Active-area
    // details aren't available" (which happened when only the construction-time snapshot was used).
    [Fact]
    public void ActiveArea_RecoversWhenDigitizerArrivesLater()
    {
        var settings = AbsoluteSettingsWith("T");
        var prof = settings.Profiles.First();
        prof.AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings(),
            Tablet = new AreaSettings { Width = 50, Height = 30, X = 25, Y = 15 },
        };

        var device = new FakeDeviceData();
        var vm = new TabletDetailViewModel(
            prof, settings, tabletDigitizer: null, deviceData: device, isDetected: () => true);

        Assert.Null(vm.Mapping.TabletArea); // nothing captured at construction and none available yet

        device.Digitizers["T"] = (100f, 60f); // specs arrive as the tablet finishes connecting
        device.RaiseDataLoaded();

        Assert.NotNull(vm.Mapping.TabletArea);
    }

    // The same late arrival, for a display pick: it maps the whole tablet. It used only the size known when the
    // page was opened, so a page first opened with the tablet unplugged fitted the pick inside the current active
    // area, and a tablet at half size stayed at half size.
    [Fact]
    public void PickingADisplay_FitsTheWholeTablet_WhenItsSizeArrivedAfterThePageOpened()
    {
        var settings = AbsoluteSettingsWith("T");
        var prof = settings.Profiles.First();
        prof.AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings(),
            Tablet = new AreaSettings { Width = 80, Height = 45, X = 50, Y = 30 }, // half of what fits
        };
        var device = new FakeDeviceData();
        var vm = new TabletDetailViewModel(prof, settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            tabletDigitizer: null, deviceData: device, isDetected: () => true, displays: () => TwoDisplays);

        device.Digitizers["T"] = (160f, 100f);
        device.RaiseDataLoaded();
        vm.Mapping.SelectedDisplayNumber = 3;

        var area = prof.AbsoluteModeSettings.Tablet;
        Assert.Equal((160f, 90f, 80f, 50f), (area.Width, area.Height, area.X, area.Y)); // 16:9, centred
        Assert.Equal(100, vm.Mapping.ActiveAreaSizePercent);
    }

    // External-change reconciliation: when the daemon's settings change outside OTA and the user has no
    // unsaved edit here, the reload is adopted silently — no banner, and later persists push the new
    // settings object (so we don't clobber the external change with the stale one).
    [Fact]
    public void ReconcileExternalChange_NoUnsavedEdit_AdoptsSilently()
    {
        var original = MappedSettings("T", 50);
        var reloaded = MappedSettings("T", 80); // an external editor widened the mapping
        Settings? pushed = null;

        var vm = new TabletDetailViewModel(
            original.Profiles.First(), original,
            applyAction: s => { pushed = s; return Task.FromResult(SettingsApplyOutcome.Live); });

        vm.ReconcileExternalChange(reloaded, reloaded.Profiles.First());

        vm.SelectMovementCommand.Execute("relative");      // any persist path goes through _settings
        Assert.Same(reloaded, pushed);                         // now persisting through the adopted settings
    }

    // (The "unsaved edit shows a banner" case was removed with the mapping Apply button: every edit on the
    // tab now auto-applies, so HasUnsavedEdit is always false and the reconcile always adopts silently.
    // The banner infrastructure is retained as an extension point — see HasUnsavedEdit.)

    // An identical reload (no real change) is a no-op: no banner, and it clears any prior one.
    [Fact]
    public void ReconcileExternalChange_SameValues_NoBanner()
    {
        var original = MappedSettings("T", 50);
        var sameValues = MappedSettings("T", 50);

        var vm = new TabletDetailViewModel(
            original.Profiles.First(), original,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

        vm.ReconcileExternalChange(sameValues, sameValues.Profiles.First());

    }

    // Calibration runs on the display the tablet is mapped to, whole, and the tab names it before you start.
    [Fact]
    public void MappedToOneDisplay_CalibratesOnIt_AndSaysWhich()
    {
        var settings = AbsoluteSettingsWith("T");
        var profile = settings.Profiles.First();
        var vm = new TabletDetailViewModel(profile, settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => true, onCalibrate: _ => Task.CompletedTask);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        MapToWholeDisplay(vm, profile, TwoDisplays[1]);

        Assert.Same(TwoDisplays[1], vm.CalibrationDisplay);
        Assert.True(vm.CanRunCalibration);
        Assert.False(vm.ShowMapToCalibrateHint);
        Assert.Equal("Calibrates on Display 3 (Wacom DTH135), the display this tablet is mapped to.", vm.CalibrationDisplayText);
        Assert.Contains(nameof(vm.CanRunCalibration), changed);
        Assert.Contains(nameof(vm.ShowMapToCalibrateHint), changed);
    }

    // Mapped to part of a display, or across several (a pen display used as a pen tablet, or wherever the display
    // toggle left it): nothing is wrong, but there is no one display to calibrate on. No Calibrate; a pointer to
    // the mapping tab instead, and no vague "your tablet's mapped display".
    [Fact]
    public void NotMappedToOneDisplay_OffersTheMappingTab_NotCalibrate()
    {
        var settings = AbsoluteSettingsWith("T");
        var profile = settings.Profiles.First();
        var vm = new TabletDetailViewModel(profile, settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => true, onCalibrate: _ => Task.CompletedTask);
        MapToWholeDisplay(vm, profile, TwoDisplays[0]);
        profile.AbsoluteModeSettings!.Display.Y += 4;   // a few pixels off the whole display, as the MovInk was
        vm.Mapping.Displays = [.. TwoDisplays];                 // the displays re-read

        Assert.Null(vm.CalibrationDisplay);
        Assert.False(vm.CanRunCalibration);
        Assert.True(vm.ShowMapToCalibrateHint);
        Assert.Equal("", vm.CalibrationDisplayText);

        TabletDetailTab? opened = null;
        vm.TabRequested += t => opened = t;
        vm.OpenMappingTabCommand.Execute(null);
        Assert.Equal(TabletDetailTab.DisplayMapping, opened);
    }

    // The empty rectangle in the drawing's place says the FIRST thing missing (#cal-ribbon): Absolute mode, then a
    // connected tablet, then one whole display, then a calibration. Each step here fixes the one named and the next
    // is said; the rectangle offers the mapping tab only when the mapping is what's missing.
    [Fact]
    public void TheEmptyRectangle_SaysTheFirstThingMissing()
    {
        var settings = AbsoluteSettingsWith("T");
        var profile = settings.Profiles.First();
        bool detected = false;
        var vm = new TabletDetailViewModel(profile, settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => detected, onCalibrate: _ => Task.CompletedTask);

        vm.IsAbsoluteOutputMode = false;
        Assert.Equal("Not in Absolute mode", vm.CalibrationEmptyTitle);
        Assert.False(vm.CanToggleCalibration);

        vm.IsAbsoluteOutputMode = true;
        Assert.Equal("Tablet not connected", vm.CalibrationEmptyTitle);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.IsTabletDetected = true;
        Assert.Equal("No display to calibrate on", vm.CalibrationEmptyTitle);
        Assert.True(vm.ShowCalibrationEmptyOpenMapping);
        Assert.Contains(nameof(vm.CalibrationEmptyTitle), changed);

        MapToWholeDisplay(vm, profile, TwoDisplays[1]);
        Assert.Equal("Not calibrated", vm.CalibrationEmptyTitle);
        Assert.False(vm.ShowCalibrationEmptyOpenMapping);
        Assert.True(vm.ShowCalibrationEmpty);
        Assert.False(vm.ShowCalibrationMappingNotice);
        Assert.False(vm.ShowCalibrationConnectNotice);
    }

    // #177: detection alone isn't enough — a connected tablet in a non-Absolute mode still can't be
    // calibrated (calibration only corrects an Absolute mapping).
    [Fact]
    public void CanRunCalibration_False_WhenDetected_ButNotAbsoluteMode()
    {
        var settings = SettingsWith("T"); // no Absolute output mode set
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            isDetected: () => true);

        Assert.True(vm.IsTabletDetected);
        Assert.False(vm.CanCalibrate);
        Assert.False(vm.CanRunCalibration);
        Assert.False(vm.ShowConnectToCalibrateHint); // not absolute → the "connect" hint doesn't apply
    }

    // Hardening (#applyloop): reloads must be side-effect-free. A data reload that reconciles into the VM —
    // whether it's identical or an adopted external change — must NEVER trigger an apply/save. This guards
    // the VM-level invariant behind the apply-loop class of bug (a loop needs a reload to re-trigger it).
    [Fact]
    public void ReconcileExternalChange_NeverTriggersAnApply()
    {
        var original = MappedSettings("T", 50);
        int applies = 0;
        var vm = new TabletDetailViewModel(
            original.Profiles.First(), original,
            applyAction: _ => { applies++; return Task.FromResult(SettingsApplyOutcome.Live); });

        // An identical reload (no real change) — reconciled, no apply.
        var same = MappedSettings("T", 50);
        vm.ReconcileExternalChange(same, same.Profiles.First());
        Assert.Equal(0, applies);

        // A genuine external change the VM adopts (RefreshFromProfile rebuilds every binding) — still no apply.
        var changed = MappedSettings("T", 80);
        vm.ReconcileExternalChange(changed, changed.Profiles.First());
        Assert.Equal(0, applies);
    }

    // Regression: the two Movement cards are command-driven (IsChecked is OneWay display-only). Selecting
    // the mode you're already on must NOT apply — the previous TwoWay-IsChecked design had the grouped
    // radios write back on every reload and fight into an infinite apply↔reload save loop.
    [Fact]
    public void SelectMovement_RedundantSelection_DoesNotApply_ButRealChangeDoes()
    {
        var settings = AbsoluteSettingsWith("T");
        int applies = 0;
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => { applies++; return Task.FromResult(SettingsApplyOutcome.Live); });

        Assert.True(vm.IsAbsoluteMode);                    // loaded as Windows Ink Absolute

        vm.SelectMovementCommand.Execute("absolute");      // already Absolute — no-op
        Assert.Equal(0, applies);                          // no apply → no save loop

        vm.SelectMovementCommand.Execute("relative");      // a genuine change to Relative
        Assert.Equal(1, applies);                          // applied exactly once
        Assert.False(vm.IsAbsoluteMode);

        vm.SelectMovementCommand.Execute("relative");      // redundant again, now on Relative
        Assert.Equal(1, applies);                          // still just the one
    }

    // The basics tab's movement cards show the profile's mode; picking the one already lit changes nothing.
    [Fact]
    public void TheMovementCards_ReflectTheMode_AndOnlyApplyOnARealPick()
    {
        var settings = AbsoluteSettingsWith("T");
        int applies = 0;
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => { applies++; return Task.FromResult(SettingsApplyOutcome.Live); });

        void Pick(ChoiceCardViewModel card) => card.Command.Execute(card.Key);
        Assert.True(vm.NormalMovementCard.IsSelected);
        Assert.False(vm.MouseLikeMovementCard.IsSelected);

        Pick(vm.NormalMovementCard);                       // the lit one — no-op
        Assert.Equal(0, applies);

        Pick(vm.MouseLikeMovementCard);                    // a real pick: Relative
        Assert.Equal(1, applies);
        Assert.False(vm.NormalMovementCard.IsSelected);
        Assert.True(vm.MouseLikeMovementCard.IsSelected);
    }

    // ── #140 output-mode generalisation — Windows regression gate (the #510 review's 0.3 acceptance) ──
    //
    // Detection now keys on the "Absolute"/"Relative" token in the mode path so OTD's NATIVE modes are
    // recognised as well as Windows Ink. These tests run on the Windows CI runner and lock the Windows
    // behaviour: the common WinInk case is covered above; here we cover native modes and the one
    // deliberate change (an Absolute click on a native-absolute tablet must not force-swap to WinInk).

    private const string NativeAbsolute = "OpenTabletDriver.Desktop.Output.AbsoluteMode";
    private const string NativeRelative = "OpenTabletDriver.Desktop.Output.RelativeMode";

    private static Settings SettingsWithMode(string tablet, string modePath)
    {
        var settings = SettingsWith(tablet);
        settings.Profiles.First().OutputMode = new PluginSettingStore(modePath) { Path = modePath };
        return settings;
    }

    [Fact]
    public void NativeAbsoluteMode_IsDetectedAsAbsolute_AndCalibratable()
    {
        var settings = SettingsWithMode("T", NativeAbsolute);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings);

        Assert.True(vm.IsAbsoluteMode);   // Absolute Movement card is checked
        Assert.True(vm.CanCalibrate);     // calibration is available on an absolute mode
    }

    [Fact]
    public void WindowsPenPointerMode_IsDetectedAsAbsolute_AndAPenMode()
    {
        // Its type name has no "Absolute" and no "WinInk", but it is an absolute pen-output mode.
        var settings = SettingsWithMode("T", OtdHealth.PenOutput.PenPointerModePath);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

        Assert.True(vm.IsAbsoluteMode);
        Assert.True(vm.CanCalibrate);
        Assert.False(vm.PressesLikeMouse);   // pressure and tilt reach apps
    }

    [Fact]
    public void NativeRelativeMode_IsDetectedAsRelative_AndNotCalibratable()
    {
        var settings = SettingsWithMode("T", NativeRelative);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings);

        Assert.False(vm.IsAbsoluteMode);
        Assert.False(vm.CanCalibrate);
    }

    [Fact]
    public void LinuxArtistMode_IsDetectedAsAbsolute_AndCalibratable()
    {
        var settings = SettingsWithMode("Huion RTP-700", OutputModePaths.LinuxArtistModePath);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings);

        Assert.True(vm.IsAbsoluteMode);
        Assert.True(vm.CanCalibrate);
    }

    // The one deliberate Windows behaviour change: clicking Absolute while already on a NATIVE absolute
    // mode is a no-op — it must NOT force-swap the tablet to Windows Ink.
    [Fact]
    public void SelectAbsolute_WhileOnNativeAbsolute_DoesNotChurnToWinInk()
    {
        var settings = SettingsWithMode("T", NativeAbsolute);
        int applies = 0;
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => { applies++; return Task.FromResult(SettingsApplyOutcome.Live); });

        vm.SelectMovementCommand.Execute("absolute");   // already absolute (native) → no-op

        Assert.Equal(0, applies);                                                 // nothing applied
        Assert.Equal(NativeAbsolute, settings.Profiles.First().OutputMode!.Path); // still native
    }

    // Normal (Like a pen) pressing turns pen output back on. A tablet on no pen mode has no method of its own, so it gets the
    // default, Windows Ink, whatever this PC supports (docs/design/per-tablet-pen-output.md).
    [Fact]
    public void PickingPressesNormally_OnANativeAbsoluteTablet_TurnsOnWindowsInk()
    {
        if (!OperatingSystem.IsWindows()) return;   // the choice is Windows-only

        var settings = SettingsWithMode("T", NativeAbsolute);
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
        Assert.True(vm.PressLikeMouseCard.IsSelected);

        vm.SelectPressModeCommand.Execute("pen");

        Assert.True(vm.PressNormallyCard.IsSelected);
        Assert.Equal(
            OtdHealth.WindowsPenOutput.DefaultAbsoluteModePath(OtdHealth.WindowsPenOutput.IsWindowsArm64),
            settings.Profiles.First().OutputMode!.Path);
    }

    [Fact]
    public async Task RelativeSensitivity_LoadsAndPersistsLinkedAndUnlinked()
    {
        var settings = SettingsWithMode("T", "VoiDPlugins.OutputMode.WinInkRelativeMode");
        settings.Profiles.First().RelativeModeSettings = new RelativeModeSettings { XSensitivity = 14, YSensitivity = 14 };
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

        Assert.True(vm.IsRelativeOutputMode);
        Assert.Equal(14, vm.RelativeXSensitivity);
        Assert.Equal(14, vm.RelativeYSensitivity);
        Assert.True(vm.LinkRelativeSensitivity);

        vm.RelativeXSensitivity = 22.5;
        Assert.Equal(22.5, vm.RelativeYSensitivity);
        await vm.FlushPendingEditsAsync();

        var rel = settings.Profiles.First().RelativeModeSettings!;
        Assert.Equal(22.5f, rel.XSensitivity);
        Assert.Equal(22.5f, rel.YSensitivity);

        vm.LinkRelativeSensitivity = false;
        vm.RelativeYSensitivity = 18;
        Assert.Equal(22.5, vm.RelativeXSensitivity);
        await vm.FlushPendingEditsAsync();

        Assert.Equal(22.5f, rel.XSensitivity);
        Assert.Equal(18f, rel.YSensitivity);
    }

    [Fact]
    public async Task RelativeSensitivity_Presets_SelectHighlightAndPersist()
    {
        var settings = SettingsWithMode("T", "VoiDPlugins.OutputMode.WinInkRelativeMode");
        settings.Profiles.First().RelativeModeSettings = new RelativeModeSettings { XSensitivity = 10, YSensitivity = 10 };
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

        // Initial 10/10 highlights the Default preset.
        Assert.True(vm.RelativeSensitivityPresets.First(p => p.Sensitivity == 10.0).IsSelected);
        Assert.Equal(1, vm.RelativeSensitivityPresets.Count(p => p.IsSelected));

        // Unlinking and picking a preset applies it to both axes cleanly and highlights that preset.
        vm.LinkRelativeSensitivity = false;
        var fast = vm.RelativeSensitivityPresets.First(p => p.Sensitivity == 25.0);
        fast.PickCommand.Execute(fast);

        Assert.Equal(25.0, vm.RelativeXSensitivity);
        Assert.Equal(25.0, vm.RelativeYSensitivity);
        Assert.True(fast.IsSelected);
        Assert.Equal(1, vm.RelativeSensitivityPresets.Count(p => p.IsSelected));

        await vm.FlushPendingEditsAsync();
        var rel = settings.Profiles.First().RelativeModeSettings!;
        Assert.Equal(25f, rel.XSensitivity);
        Assert.Equal(25f, rel.YSensitivity);

        // Diverging X/Y clears the uniform preset selection.
        vm.RelativeXSensitivity = 18.0;
        Assert.DoesNotContain(vm.RelativeSensitivityPresets, p => p.IsSelected);
    }

    private static (Func<string, string?> Read, Action<string, string> Write) CreateMemoryPrefs()
    {
        var store = new Dictionary<string, string>(StringComparer.Ordinal);
        return (
            key => store.TryGetValue(key, out var val) ? val : null,
            (key, value) => store[key] = value);
    }

    [Fact]
    public async Task WheelAppPreset_AppliesBothDirections_AndRemembersSelectedApp()
    {
        var prefs = CreateMemoryPrefs();
        var settings = SettingsWithMode("Huion RTM-500", "VoiDPlugins.OutputMode.WinInkRelativeMode");
        settings.Profiles.First().BindingSettings.WheelBindings.Add(new OpenTabletDriver.Desktop.Profiles.WheelBindingSettings
        {
            StepSize = 45,
            ClockwiseActivationThreshold = 45,
            CounterClockwiseActivationThreshold = 45,
        });
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            readPreference: prefs.Read,
            writePreference: prefs.Write);

        var wheel = Assert.Single(vm.Wheels);
        var kritaTab = wheel.AppTabs.First(t => t.Key == "krita");
        kritaTab.PickCommand.Execute(kritaTab);
        var rotatePair = wheel.AppPairPresets.First(p => p.Pair.Id == "krita-pair-rotate");
        await rotatePair.PickCommand.ExecuteAsync(rotatePair);

        // RefreshWheels rebuilds WheelEditor; selected app & active preset stay intact, and both stores update.
        var rebuilt = Assert.Single(vm.Wheels);
        Assert.True(rebuilt.AppTabs.First(t => t.Key == "krita").IsSelected);
        Assert.True(rebuilt.AppPairPresets.First(p => p.Pair.Id == "krita-pair-rotate").IsSelected);
        Assert.Equal("6", rebuilt.Clockwise.Summary);
        Assert.Equal("4", rebuilt.CounterClockwise.Summary);
    }

    [Fact]
    public async Task TabletAndPenButtonPresets_ApplyHighlightAndClear()
    {
        var prefs = CreateMemoryPrefs();
        var settings = SettingsWithMode("Huion RTM-500", "VoiDPlugins.OutputMode.WinInkRelativeMode");
        var bs = settings.Profiles.First().BindingSettings;
        bs.AuxButtons = new PluginSettingStoreCollection { null!, null!, null!, null! };
        bs.PenButtons = new PluginSettingStoreCollection { null!, null! };

        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            readPreference: prefs.Read,
            writePreference: prefs.Write);

        // 1. Tablet Buttons app tabs + preset packs populate all 4 aux buttons and update selection.
        var krita = vm.TabletButtonPresets.First(p => p.Preset.Id == "tab-krita-color");
        await krita.PickCommand.ExecuteAsync(krita);

        Assert.True(krita.IsSelected);
        Assert.Equal(4, vm.AuxButtons.Count);
        Assert.Equal("E · Shift+I · Ctrl+Z · Space", krita.Summary);
        Assert.Contains("B4:", krita.Description);
        Assert.DoesNotContain("B5:", krita.Description);
        Assert.DoesNotContain("B6:", krita.Description);
        Assert.Equal("E", vm.AuxButtons[0].Summary);
        Assert.Equal("Shift + I", vm.AuxButtons[1].Summary);

        var brushPicker = vm.TabletButtonPresets.First(p => p.Preset.Id == "tab-krita-brush");
        Assert.Equal("[ · ] · P · E", brushPicker.Summary);

        // Pen presets also scope their summary & tooltip to the pen's actual barrel button count (2 on RTM-500).
        var penFirst = vm.PenButtonPresets.First(p => p.Preset.Id == "pen-krita-erase-color");
        Assert.Equal("B1: E · B2: Shift+I", penFirst.Summary);
        Assert.Contains("B2:", penFirst.Description);
        Assert.DoesNotContain("B3:", penFirst.Description);

        // Switching to Photoshop app tab offers Photoshop's Erase + Eyedropper preset.
        var psTab = vm.TabletButtonAppTabs.First(t => t.Key == "photoshop");
        psTab.PickCommand.Execute(psTab);
        var psColor = vm.TabletButtonPresets.First(p => p.Preset.Id == "tab-ps-color");
        await psColor.PickCommand.ExecuteAsync(psColor);
        Assert.True(psColor.IsSelected);
        Assert.Equal("E", vm.AuxButtons[0].Summary);
        Assert.Equal("Alt", vm.AuxButtons[1].Summary);

        // Switching to General -> Browser overwrites all 4 and updates selection.
        var genTab = vm.TabletButtonAppTabs.First(t => t.Key == "general");
        genTab.PickCommand.Execute(genTab);
        var browser = vm.TabletButtonPresets.First(p => p.Preset.Id == "tab-browser");
        await browser.PickCommand.ExecuteAsync(browser);
        Assert.True(browser.IsSelected);
        Assert.Equal("Alt + Left", vm.AuxButtons[0].Summary);

        // Switching to GIMP / Aseprite / Figma exposes dedicated app preset packs cleanly.
        var gimpTab = vm.TabletButtonAppTabs.First(t => t.Key == "gimp");
        gimpTab.PickCommand.Execute(gimpTab);
        var gimpColor = vm.TabletButtonPresets.First(p => p.Preset.Id == "tab-gimp-color");
        await gimpColor.PickCommand.ExecuteAsync(gimpColor);
        Assert.True(gimpColor.IsSelected);
        Assert.Equal("Shift + E", vm.AuxButtons[0].Summary);
        Assert.Equal("O", vm.AuxButtons[1].Summary);

        var figmaTab = vm.TabletButtonAppTabs.First(t => t.Key == "figma");
        figmaTab.PickCommand.Execute(figmaTab);
        var figmaDesign = vm.TabletButtonPresets.First(p => p.Preset.Id == "tab-figma-design");
        await figmaDesign.PickCommand.ExecuteAsync(figmaDesign);
        Assert.True(figmaDesign.IsSelected);
        Assert.Equal("V", vm.AuxButtons[0].Summary);

        // Clear All resets all 4 aux buttons to Do nothing and clears preset highlight.
        await vm.ClearAllAuxButtonsCommand.ExecuteAsync(null);
        Assert.All(vm.AuxButtons, b => Assert.Equal("Do nothing", b.Summary));
        Assert.DoesNotContain(vm.TabletButtonPresets, p => p.IsSelected);

        // 2. Pen Buttons app tabs & presets work cleanly in Windows Ink mode without hazards.
        // Krita defaults first -> Eraser + Show Color Selector, Hold Picker & Pop-up Palette
        var kritaColor = vm.PenButtonPresets.First(p => p.Preset.Id == "pen-krita-erase-color");
        await kritaColor.PickCommand.ExecuteAsync(kritaColor);
        Assert.True(kritaColor.IsSelected);
        Assert.Equal("E", vm.PenButtonRows[0].Summary);
        Assert.Equal("Shift + I", vm.PenButtonRows[1].Summary);
        Assert.All(vm.PenButtonRows, r => Assert.False(r.HasWarning));

        var kritaHold = vm.PenButtonPresets.First(p => p.Preset.Id == "pen-krita-erase-hold");
        await kritaHold.PickCommand.ExecuteAsync(kritaHold);
        Assert.True(kritaHold.IsSelected);
        Assert.Equal("E", vm.PenButtonRows[0].Summary);
        Assert.Equal("Ctrl", vm.PenButtonRows[1].Summary);

        var kritaPalette = vm.PenButtonPresets.First(p => p.Preset.Id == "pen-krita-erase-palette");
        await kritaPalette.PickCommand.ExecuteAsync(kritaPalette);
        Assert.True(kritaPalette.IsSelected);
        Assert.Equal("E", vm.PenButtonRows[0].Summary);
        Assert.True(vm.PenButtonRows[1].IsShortcut);
        Assert.Equal("Right click", vm.PenButtonRows[1].Summary);
        Assert.False(vm.PenButtonRows[1].HasWarning);

        // Photoshop Erase + Eyedropper
        var penPsTab = vm.PenButtonAppTabs.First(t => t.Key == "photoshop");
        penPsTab.PickCommand.Execute(penPsTab);
        var psErasePicker = vm.PenButtonPresets.First(p => p.Preset.Id == "pen-ps-erase-picker");
        await psErasePicker.PickCommand.ExecuteAsync(psErasePicker);
        Assert.True(psErasePicker.IsSelected);
        Assert.Equal("E", vm.PenButtonRows[0].Summary);
        Assert.Equal("Alt", vm.PenButtonRows[1].Summary);

        // Blender Sample Color + Undo & Sculpt Hold
        var penBlTab = vm.PenButtonAppTabs.First(t => t.Key == "blender");
        penBlTab.PickCommand.Execute(penBlTab);
        var blColor = vm.PenButtonPresets.First(p => p.Preset.Id == "pen-blender-color-undo");
        await blColor.PickCommand.ExecuteAsync(blColor);
        Assert.True(blColor.IsSelected);
        Assert.Equal("Shift + X", vm.PenButtonRows[0].Summary);
        Assert.Equal("Ctrl + Z", vm.PenButtonRows[1].Summary);

        // Aseprite Pencil + Erase
        var penAseTab = vm.PenButtonAppTabs.First(t => t.Key == "aseprite");
        penAseTab.PickCommand.Execute(penAseTab);
        var asePencil = vm.PenButtonPresets.First(p => p.Preset.Id == "pen-ase-pencil-erase");
        await asePencil.PickCommand.ExecuteAsync(asePencil);
        Assert.True(asePencil.IsSelected);
        Assert.Equal("B", vm.PenButtonRows[0].Summary);
        Assert.Equal("E", vm.PenButtonRows[1].Summary);

        // General Native Default stays adaptive Barrel Switch; all Menu/Right-Click presets use Mouse Right click.
        Assert.All(
            ButtonPresets.PenPresets.Where(p => p.Id != "pen-native"),
            p => Assert.DoesNotContain(p.Slots, s => s.UseDefaultAction));

        var penGenTab = vm.PenButtonAppTabs.First(t => t.Key == "general");
        penGenTab.PickCommand.Execute(penGenTab);
        var penBrowser = vm.PenButtonPresets.First(p => p.Preset.Id == "pen-browser");
        await penBrowser.PickCommand.ExecuteAsync(penBrowser);
        Assert.True(penBrowser.IsSelected);
        Assert.True(vm.PenButtonRows[0].IsShortcut);
        Assert.Equal("Right click", vm.PenButtonRows[0].Summary);
        Assert.False(vm.PenButtonRows[0].HasWarning);

        var native = vm.PenButtonPresets.First(p => p.Preset.Id == "pen-native");
        await native.PickCommand.ExecuteAsync(native);
        Assert.True(native.IsSelected);
        Assert.All(vm.PenButtonRows, r => Assert.True(r.IsDefaultAction));
    }

    [Fact]
    public async Task TabletButtonPresets_SixKeys_AssignsAllSixButtons_ForHuionRtp700()
    {
        var prefs = CreateMemoryPrefs();
        var settings = AbsoluteSettingsWith("Huion RTP-700");
        var profile = settings.Profiles.First();
        profile.BindingSettings.AuxButtons = [null!, null!, null!, null!, null!, null!];

        var vm = new TabletDetailViewModel(
            profile,
            settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            readPreference: prefs.Read,
            writePreference: prefs.Write);

        Assert.Equal(6, vm.AuxButtons.Count);
        var krita = vm.TabletButtonPresets.First(p => p.Preset.Id == "tab-krita-color");
        Assert.Equal("E · Shift+I · Ctrl+Z · Space · [ · ]", krita.Summary);
        Assert.Contains("B5:", krita.Description);
        Assert.Contains("B6:", krita.Description);
        Assert.All(ButtonPresets.TabletPresets, p =>
        {
            Assert.Equal(6, p.Buttons.Count);
            Assert.Contains("B5:", ButtonPresets.DescribeTabletPreset(p, 6));
            Assert.Contains("B6:", ButtonPresets.DescribeTabletPreset(p, 6));
            Assert.DoesNotContain("B5:", ButtonPresets.DescribeTabletPreset(p, 4));
            Assert.DoesNotContain("B6:", ButtonPresets.DescribeTabletPreset(p, 4));
        });
        await krita.PickCommand.ExecuteAsync(krita);

        Assert.True(krita.IsSelected);
        Assert.Equal("E", vm.AuxButtons[0].Summary);
        Assert.Equal("Shift + I", vm.AuxButtons[1].Summary);
        Assert.Equal("Ctrl + Z", vm.AuxButtons[2].Summary);
        Assert.Equal("Space", vm.AuxButtons[3].Summary);
        Assert.Equal("LeftBracket", vm.AuxButtons[4].Summary);
        Assert.Equal("RightBracket", vm.AuxButtons[5].Summary);

        var genTab = vm.TabletButtonAppTabs.First(t => t.Key == "general");
        genTab.PickCommand.Execute(genTab);
        var scrollMouse = vm.TabletButtonPresets.First(p => p.Preset.Id == "tab-scroll-mouse");
        Assert.Equal("Scr ↑ · Scr ↓ · RMB · MMB · Back · Fwd", scrollMouse.Summary);
        await scrollMouse.PickCommand.ExecuteAsync(scrollMouse);
        Assert.True(scrollMouse.IsSelected);
        Assert.Equal("Back button", vm.AuxButtons[4].Summary);
        Assert.Equal("Forward button", vm.AuxButtons[5].Summary);
    }

    [Fact]
    public async Task WheelAppPreset_PersistsExplicitBrowserSelection_AcrossRestart_InsteadOfKrita()
    {
        var prefs = CreateMemoryPrefs();
        var settings = SettingsWithMode("Huion RTM-500", "VoiDPlugins.OutputMode.WinInkRelativeMode");
        settings.Profiles.First().BindingSettings.WheelBindings.Add(new OpenTabletDriver.Desktop.Profiles.WheelBindingSettings
        {
            StepSize = 45,
            ClockwiseActivationThreshold = 45,
            CounterClockwiseActivationThreshold = 45,
        });

        TabletDetailViewModel NewVm() => new(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            readPreference: prefs.Read,
            writePreference: prefs.Write);

        var vm = NewVm();
        var wheel = Assert.Single(vm.Wheels);
        var browserTab = wheel.AppTabs.First(t => t.Key == "browser");
        browserTab.PickCommand.Execute(browserTab);
        // 0.5x vertical scroll (web-pair-smooth) has identical bindings to Krita's krita-pair-scroll;
        // after reboot the saved explicit app ("browser") must win over top-down DetectAppKey ("krita").
        var fineScroll = wheel.AppPairPresets.First(p => p.Pair.Id == "web-pair-smooth");
        await fineScroll.PickCommand.ExecuteAsync(fineScroll);

        var restarted = NewVm();
        var restartedWheel = Assert.Single(restarted.Wheels);
        Assert.True(restartedWheel.AppTabs.First(t => t.Key == "browser").IsSelected);
        Assert.False(restartedWheel.AppTabs.First(t => t.Key == "krita").IsSelected);
        Assert.True(restartedWheel.AppPairPresets.First(p => p.Pair.Id == "web-pair-smooth").IsSelected);

        // Switching only the tab without applying a preset also survives restart.
        var figmaTab = restartedWheel.AppTabs.First(t => t.Key == "figma");
        figmaTab.PickCommand.Execute(figmaTab);
        var afterTabSwitch = NewVm();
        Assert.True(Assert.Single(afterTabSwitch.Wheels).AppTabs.First(t => t.Key == "figma").IsSelected);
    }

    [Fact]
    public async Task TabletAndPenButtonPresets_PersistExplicitSelections_AcrossRestart()
    {
        var prefs = CreateMemoryPrefs();
        var settings = SettingsWithMode("Huion RTM-500", "VoiDPlugins.OutputMode.WinInkRelativeMode");
        var bs = settings.Profiles.First().BindingSettings;
        bs.AuxButtons = new PluginSettingStoreCollection { null!, null!, null!, null! };
        bs.PenButtons = new PluginSettingStoreCollection { null!, null! };

        TabletDetailViewModel NewVm() => new(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            readPreference: prefs.Read,
            writePreference: prefs.Write);

        var vm = NewVm();
        var genTab = vm.TabletButtonAppTabs.First(t => t.Key == "general");
        genTab.PickCommand.Execute(genTab);
        var readerDocs = vm.TabletButtonPresets.First(p => p.Preset.Id == "tab-system");
        await readerDocs.PickCommand.ExecuteAsync(readerDocs);

        var penPsTab = vm.PenButtonAppTabs.First(t => t.Key == "photoshop");
        penPsTab.PickCommand.Execute(penPsTab);
        var psPen = vm.PenButtonPresets.First(p => p.Preset.Id == "pen-ps-erase-picker");
        await psPen.PickCommand.ExecuteAsync(psPen);

        var restarted = NewVm();
        Assert.True(restarted.TabletButtonAppTabs.First(t => t.Key == "general").IsSelected);
        Assert.False(restarted.TabletButtonAppTabs.First(t => t.Key == "krita").IsSelected);
        Assert.True(restarted.TabletButtonPresets.First(p => p.Preset.Id == "tab-system").IsSelected);

        Assert.True(restarted.PenButtonAppTabs.First(t => t.Key == "photoshop").IsSelected);
        Assert.False(restarted.PenButtonAppTabs.First(t => t.Key == "krita").IsSelected);
        Assert.True(restarted.PenButtonPresets.First(p => p.Preset.Id == "pen-ps-erase-picker").IsSelected);

        // Selecting just a tab (without clicking a preset card) also persists across restart.
        var blenderTab = restarted.TabletButtonAppTabs.First(t => t.Key == "blender");
        blenderTab.PickCommand.Execute(blenderTab);
        var aseTab = restarted.PenButtonAppTabs.First(t => t.Key == "aseprite");
        aseTab.PickCommand.Execute(aseTab);

        var afterTabSwitch = NewVm();
        Assert.True(afterTabSwitch.TabletButtonAppTabs.First(t => t.Key == "blender").IsSelected);
        Assert.True(afterTabSwitch.PenButtonAppTabs.First(t => t.Key == "aseprite").IsSelected);
    }

    [Fact]
    public void ButtonAndWheelPresets_AutoDetectApp_WhenNoExplicitPreferenceSaved()
    {
        var prefs = CreateMemoryPrefs();
        var settings = SettingsWithMode("Huion RTM-500", "VoiDPlugins.OutputMode.WinInkRelativeMode");
        var bs = settings.Profiles.First().BindingSettings;

        var readerPreset = ButtonPresets.TabletPresets.First(p => p.Id == "tab-system");
        bs.AuxButtons = new PluginSettingStoreCollection(
            readerPreset.Buttons.Take(4).Select(b => AuxKeyBinding.MakeBinding(b)!));

        var psPenPreset = ButtonPresets.PenPresets.First(p => p.Id == "pen-ps-erase-picker");
        bs.PenButtons = new PluginSettingStoreCollection(
            psPenPreset.Slots.Take(2).Select((slot, i) => ButtonPresets.BuildPenSlotStore(slot, i + 1)!));

        var fastWeb = AppScrollPresets.Apps.First(a => a.Key == "browser")
            .WheelPairs.First(p => p.Id == "web-pair-fast");
        bs.WheelBindings.Add(new OpenTabletDriver.Desktop.Profiles.WheelBindingSettings
        {
            StepSize = 45,
            ClockwiseActivationThreshold = 45,
            CounterClockwiseActivationThreshold = 45,
            CounterClockwiseRotation = AuxKeyBinding.MakeBinding(fastWeb.Clockwise),
            ClockwiseRotation = AuxKeyBinding.MakeBinding(fastWeb.CounterClockwise),
        });

        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            readPreference: prefs.Read,
            writePreference: prefs.Write);

        Assert.True(vm.TabletButtonAppTabs.First(t => t.Key == "general").IsSelected);
        Assert.True(vm.TabletButtonPresets.First(p => p.Preset.Id == "tab-system").IsSelected);
        Assert.True(vm.PenButtonAppTabs.First(t => t.Key == "photoshop").IsSelected);
        Assert.True(vm.PenButtonPresets.First(p => p.Preset.Id == "pen-ps-erase-picker").IsSelected);
        Assert.True(Assert.Single(vm.Wheels).AppTabs.First(t => t.Key == "browser").IsSelected);
        Assert.True(Assert.Single(vm.Wheels).AppPairPresets.First(p => p.Pair.Id == "web-pair-fast").IsSelected);
    }

    [Fact]
    public async Task SwapPenButtons_SwapsShortcutsDefaultsAndDisabledCleanly()
    {
        var prefs = CreateMemoryPrefs();
        var settings = SettingsWithMode("Huion RTM-500", "VoiDPlugins.OutputMode.WinInkRelativeMode");
        var bs = settings.Profiles.First().BindingSettings;
        bs.PenButtons = new PluginSettingStoreCollection
        {
            AuxKeyBinding.MakeBinding(new AuxBinding(AuxKind.Keyboard, new AuxCombo(false, false, false, "E"), AuxKeyBinding.None, AuxKeyBinding.None))!,
            AuxKeyBinding.MakeBinding(new AuxBinding(AuxKind.Keyboard, new AuxCombo(false, true, false, "I"), AuxKeyBinding.None, AuxKeyBinding.None))!,
        };

        var vm = new TabletDetailViewModel(
            settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            readPreference: prefs.Read,
            writePreference: prefs.Write);

        Assert.True(vm.CanSwapPenButtons);
        Assert.False(vm.CanSwapPenButtons2And3);

        // Shortcut <-> Shortcut
        await vm.SwapPenButtons1And2Command.ExecuteAsync(null);
        Assert.Equal("Shift + I", vm.PenButtonRows[0].Summary);
        Assert.Equal("E", vm.PenButtonRows[1].Summary);

        // Default action <-> Shortcut rewrites Adaptive Binding slot so Default action lights on destination slot.
        await vm.PenButtonRows[0].UseDefaultActionCommand.ExecuteAsync(null);
        Assert.True(vm.PenButtonRows[0].IsDefaultAction);
        await vm.SwapPenButtons1And2Command.ExecuteAsync(null);
        Assert.Equal("E", vm.PenButtonRows[0].Summary);
        Assert.True(vm.PenButtonRows[0].IsShortcut);
        Assert.True(vm.PenButtonRows[1].IsDefaultAction);
        Assert.Equal(PenSwitchBindingMode.Auto,
            PenSwitchBinding.DetectMode(bs.PenButtons[1], PenSwitchKind.PenButton, 2));

        // Disabled <-> Default action
        await vm.PenButtonRows[0].DisableCommand.ExecuteAsync(null);
        Assert.True(vm.PenButtonRows[0].IsDisabled);
        await vm.SwapPenButtons1And2Command.ExecuteAsync(null);
        Assert.True(vm.PenButtonRows[0].IsDefaultAction);
        Assert.True(vm.PenButtonRows[1].IsDisabled);
        Assert.Equal(PenSwitchBindingMode.Auto,
            PenSwitchBinding.DetectMode(bs.PenButtons[0], PenSwitchKind.PenButton, 1));

        // 3-button pen exposes Swap B2 <-> B3 cleanly
        var threeSettings = SettingsWithMode("Pro Tablet", "VoiDPlugins.OutputMode.WinInkAbsoluteMode");
        threeSettings.Profiles.First().BindingSettings.PenButtons = new PluginSettingStoreCollection
        {
            PenButtonBinding.MakeDefault(1),
            AuxKeyBinding.MakeBinding(new AuxBinding(AuxKind.Keyboard, new AuxCombo(false, false, false, "B"), AuxKeyBinding.None, AuxKeyBinding.None))!,
            PenButtonBinding.MakeDefault(3),
        };
        var vm3 = new TabletDetailViewModel(
            threeSettings.Profiles.First(), threeSettings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            readPreference: prefs.Read,
            writePreference: prefs.Write);
        Assert.True(vm3.CanSwapPenButtons);
        Assert.True(vm3.CanSwapPenButtons2And3);
        await vm3.SwapPenButtons2And3Command.ExecuteAsync(null);
        Assert.True(vm3.PenButtonRows[1].IsDefaultAction);
        Assert.Equal("B", vm3.PenButtonRows[2].Summary);

        // 1-button pen hides swap controls and safely no-ops
        var oneSettings = SettingsWithMode("Single Pen", "VoiDPlugins.OutputMode.WinInkAbsoluteMode");
        oneSettings.Profiles.First().BindingSettings.PenButtons = new PluginSettingStoreCollection
        {
            PenButtonBinding.MakeDefault(1),
        };
        var vm1 = new TabletDetailViewModel(
            oneSettings.Profiles.First(), oneSettings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            readPreference: prefs.Read,
            writePreference: prefs.Write);
        Assert.False(vm1.CanSwapPenButtons);
        Assert.False(vm1.CanSwapPenButtons2And3);
        await vm1.SwapPenButtons1And2Command.ExecuteAsync(null);
        Assert.True(vm1.PenButtonRows[0].IsDefaultAction);
    }

    // Tablet › basics: each tablet picks its own method, and the pick keeps the movement direction.
    [Fact]
    public async Task PickingPenPointer_MovesAnAbsoluteWindowsInkTablet()
    {
        if (!OperatingSystem.IsWindows() || OpenTabletArtist.Services.PenOutputMethod.PenPointerSupported == false) return;

        var settings = SettingsWithMode("T", OtdHealth.PenOutput.WinInkAbsoluteModePath);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
        Assert.Equal(OtdHealth.PenOutputBackend.VMultiWindowsInk, vm.PenMethod);

        await vm.SelectPenMethodCommand.ExecuteAsync("penpointer");

        Assert.Equal(OtdHealth.PenOutput.PenPointerModePath, settings.Profiles.First().OutputMode!.Path);
    }

    [Fact]
    public async Task PickingWindowsInk_TurnsPenModeOn_AndKeepsRelative()
    {
        if (!OperatingSystem.IsWindows()) return;

        var settings = SettingsWithMode("T", "OpenTabletDriver.Desktop.Output.RelativeMode");
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));
        Assert.Null(vm.PenMethod);

        await vm.SelectPenMethodCommand.ExecuteAsync("winink");

        Assert.Equal(OtdHealth.PenOutput.WinInkRelativeModePath, settings.Profiles.First().OutputMode!.Path);
    }

    [Fact]
    public async Task PickingPenPointer_OnARelativeTablet_ChangesNothing()
    {
        if (!OperatingSystem.IsWindows()) return;

        var settings = SettingsWithMode("T", OtdHealth.PenOutput.WinInkRelativeModePath);
        var vm = new TabletDetailViewModel(settings.Profiles.First(), settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

        await vm.SelectPenMethodCommand.ExecuteAsync("penpointer");

        Assert.Equal(OtdHealth.PenOutput.WinInkRelativeModePath, settings.Profiles.First().OutputMode!.Path);
    }
}
