using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Converters;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop;
using OtdInterop.Tests;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The artist-workflow additions as laid-out controls: per-app switching on the Presets page, the HUD
/// switches and availability note on the Hotkeys page, the update check on About, and left-handed mode
/// and mode cycling on the tablet page. Bindings here are resolved at run time, so only showing the view
/// proves they reach something.
/// </summary>
public class WorkflowViewTests
{
    private sealed class NoHotkeys : IProfileHotkeys
    {
        public HotkeyChord? GetChord(string snapshot) => null;
        public HotkeySetResult SetHotkey(string snapshot, HotkeyChord chord) => HotkeySetResult.Ok;
        public void ClearHotkey(string snapshot) { }
        public void Sync(IEnumerable<string> snapshotNames) { }
        public void RenameSnapshot(string oldName, string newName) { }
    }

    private sealed class NoMonitorHotkey : IMonitorCycleHotkey
    {
        public HotkeyChord? GetChord() => null;
        public HotkeySetResult SetHotkey(HotkeyChord chord) => HotkeySetResult.Ok;
        public void ClearHotkey() { }
    }

    private sealed class FixedChecker(UpdateCheckResult result) : IUpdateChecker
    {
        public Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken cancellation = default)
            => Task.FromResult(result);
    }

    private static IEnumerable<string> VisibleText(Control view) =>
        view.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!);

    [AvaloniaFact]
    public async Task PresetsView_ShowsTheAutoSwitchToggle_AndEachPresetsApps()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"otaautoview_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var store = new PresetStore(NullOtdLog.Instance);
            store.Save(new Settings(), Path.Combine(dir, "Painting.json"));
            store.Save(new Settings(), Path.Combine(dir, "Retouch.json"));
            var coordinator = new FakeSettingsCoordinator { CurrentSettings = new Settings() };
            var auto = new FakeAppAutoSwitch();
            auto.SetApps("Painting", ["krita", "Clip Studio Paint"]);
            var vm = new PresetsViewModel(store, coordinator, new FakeDeviceData(), new FakeDialogService(), new NoHotkeys(),
                new ProfileSwitchService(coordinator, store, () => dir), auto)
            { PresetDirectory = dir };
            await vm.LoadAsync();

            using var errors = BindingErrors.Capture();
            var view = new PresetsView { DataContext = vm };
            var window = HarnessTests.Show(view);
            errors.AssertNone(nameof(PresetsView));

            Assert.Contains("krita, Clip Studio Paint", VisibleText(view));
            var appIcons = view.GetVisualDescendants().OfType<PathIcon>()
                .Where(p => p.IsEffectivelyVisible && p.DataContext is "krita" or "Clip Studio Paint")
                .ToList();
            Assert.Equal(2, appIcons.Count);
            Assert.All(appIcons, p => Assert.NotNull(p.Data));
            var toggle = view.GetVisualDescendants().OfType<CheckBox>()
                .Single(c => Equals(c.Content, "Switch presets with the focused app"));
            Assert.True(toggle.IsEffectivelyVisible);
            Assert.False(toggle.IsChecked);

            toggle.IsChecked = true;
            Dispatcher.UIThread.RunJobs();

            Assert.True(auto.Enabled);
            window.Close();
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public async Task PresetsView_HidesAutoSwitch_WhereTheFocusedAppCannotBeRead()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"otaautoview_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var store = new PresetStore(NullOtdLog.Instance);
            var coordinator = new FakeSettingsCoordinator { CurrentSettings = new Settings() };
            var vm = new PresetsViewModel(store, coordinator, new FakeDeviceData(), new FakeDialogService(), new NoHotkeys(),
                new ProfileSwitchService(coordinator, store, () => dir), new FakeAppAutoSwitch { IsSupported = false })
            { PresetDirectory = dir };
            await vm.LoadAsync();

            var view = new PresetsView { DataContext = vm };
            var window = HarnessTests.Show(view);

            var toggle = view.GetVisualDescendants().OfType<CheckBox>()
                .Single(c => Equals(c.Content, "Switch presets with the focused app"));
            Assert.False(toggle.IsEffectivelyVisible);
            window.Close();
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public async Task HotkeysView_ShowsTheWaylandNote_TheTouchStripRow_AndTheHudSwitches()
    {
        AppSettings.Remove(ActionHud.EnabledKey);
        AppSettings.Remove(ActionHud.ExpressKeysKey);
        try
        {
            var vm = new HotkeysViewModel(new NoHotkeys(), new NoMonitorHotkey(), new FakeDialogService(),
                new FakeDeviceData(), new FakeTouchStripCycle(), HotkeyAvailability.Limited);
            await vm.LoadAsync();

            using var errors = BindingErrors.Capture();
            var view = new HotkeysView { DataContext = vm };
            var window = HarnessTests.Show(view);
            errors.AssertNone(nameof(HotkeysView));

            var text = VisibleText(view).ToList();
            Assert.Contains(text, t => t.Contains("Wayland"));
            Assert.Contains("Cycle touch strip mode", text);

            // Off until asked for, and the express-key option waits on the main switch.
            var hud = view.GetVisualDescendants().OfType<ToggleSetting>()
                .Single(t => t.Label == "Show a HUD for tablet actions");
            var keys = view.GetVisualDescendants().OfType<ToggleSetting>()
                .Single(t => t.Label.Contains("express key", StringComparison.OrdinalIgnoreCase));
            Assert.False(hud.IsChecked);
            Assert.False(keys.IsEnabled);

            hud.IsChecked = true;
            Dispatcher.UIThread.RunJobs();

            Assert.True(ActionHud.Enabled);
            Assert.True(keys.IsEnabled);
            Assert.True(ActionHud.WantsExpressKeys);
            window.Close();
        }
        finally
        {
            AppSettings.Remove(ActionHud.EnabledKey);
            AppSettings.Remove(ActionHud.ExpressKeysKey);
        }
    }

    [AvaloniaFact]
    public void HotkeysView_ShowsNoNote_WhenHotkeysSimplyWork()
    {
        var vm = new HotkeysViewModel(new NoHotkeys(), new NoMonitorHotkey(), new FakeDialogService(), new FakeDeviceData());
        var view = new HotkeysView { DataContext = vm };
        var window = HarnessTests.Show(view);

        Assert.DoesNotContain(view.GetVisualDescendants().OfType<Alert>(), a => a.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void AboutView_ChecksForUpdates_AndOffersTheDownload()
    {
        var prefs = new Dictionary<string, string>();
        var vm = new AboutViewModel(
            updates: new FixedChecker(new(UpdateCheckStatus.UpdateAvailable, "v99.0.0", UpdateVersion.ReleasesUrl + "/tag/v99.0.0")),
            readPreference: key => prefs.GetValueOrDefault(key),
            writePreference: (key, value) => prefs[key] = value);

        using var errors = BindingErrors.Capture();
        var view = new AboutView { DataContext = vm };
        var window = HarnessTests.Show(view);
        errors.AssertNone(nameof(AboutView));

        var check = view.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Check for updates"));
        Assert.DoesNotContain(VisibleText(view), t => t.Contains("v99.0.0"));

        check.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(VisibleText(view), t => t.Contains("v99.0.0"));

        // The startup check is opt-in, and the switch is what opts in.
        var auto = view.GetVisualDescendants().OfType<ToggleSetting>()
            .Single(t => t.Label == "Check for updates when OpenTabletArtist starts");
        Assert.False(auto.IsChecked);
        auto.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("true", prefs[AboutViewModel.AutoCheckKey]);
        window.Close();
    }

    private static (TabletDetailViewModel Vm, Profile Profile) TabletWithAStrip(Dictionary<string, string> prefs)
    {
        var bindings = new BindingSettings();
        for (int i = 0; i < 4; i++) bindings.AuxButtons.Add(null);
        bindings.PenButtons.Add(null);
        bindings.PenButtons.Add(null);
        bindings.WheelBindings.Add(new WheelBindingSettings());
        var profile = new Profile
        {
            Tablet = "Huion RTM-500",
            OutputMode = TestOtd.Output(),
            BindingSettings = bindings,
            AbsoluteModeSettings = new AbsoluteModeSettings
            {
                Display = new AreaSettings(),
                Tablet = new AreaSettings { Width = 160, Height = 100, X = 80, Y = 50 },
            },
        };
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        var vm = new TabletDetailViewModel(profile, settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            refreshAction: () => Task.FromResult<(Settings?, Profile?)>((settings, profile)),
            tabletDigitizer: (160f, 100f),
            readPreference: key => prefs.GetValueOrDefault(key),
            writePreference: (key, value) => prefs[key] = value);
        return (vm, profile);
    }

    [AvaloniaFact]
    public void MappingTab_LeftHandedSwitch_FlipsAreaAndStripOnly_AndButtonsTabReversesKeys()
    {
        var prefs = new Dictionary<string, string>();
        var (vm, profile) = TabletWithAStrip(prefs);
        vm.RequestTab(TabletDetailTab.DisplayMapping);

        using var errors = BindingErrors.Capture();
        var view = new TabletDetailView { DataContext = vm };
        var window = HarnessTests.Show(view);
        errors.AssertNone(nameof(TabletDetailView));

        // Reverse express key order is no longer on the Mapping tab.
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<CheckBox>(),
            c => c.Content is string s && s.Contains("express key", StringComparison.OrdinalIgnoreCase));

        var invertStrip = view.GetVisualDescendants().OfType<CheckBox>()
            .Single(c => c.Content is string s && s.Contains("touch strip", StringComparison.OrdinalIgnoreCase));
        Assert.True(invertStrip.IsEffectivelyVisible);
        Assert.True(invertStrip.IsEffectivelyEnabled);
        Assert.Contains("Buttons", vm.LeftHandedOptionsHint);
        Assert.False(view.FindControl<Border>("LeftHanded180WarningBanner")!.IsEffectivelyVisible);

        vm.LeftHanded = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(180, profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.True(invertStrip.IsEffectivelyEnabled); // toggleable live while Left-handed mode is on
        Assert.Contains("Active", vm.LeftHandedOptionsHint);
        Assert.False(view.FindControl<Border>("LeftHanded180WarningBanner")!.IsEffectivelyVisible);

        // Reverse express key order lives on the Buttons tab and works independently.
        view.FindControl<RadioButton>("ButtonsTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        var reverseButton = view.FindControl<Button>("ReverseAuxButtonsButton")!;
        Assert.True(reverseButton.IsEffectivelyVisible);
        Assert.True(reverseButton.IsEffectivelyEnabled);
        Assert.Contains("Reverse order", reverseButton.Content?.ToString());
        window.Close();
    }

    [AvaloniaFact]
    public void MouseTab_VisibleOnlyInMouseLikeMode_AndShowsSensitivityControls()
    {
        var prefs = new Dictionary<string, string>();
        var (vm, _) = TabletWithAStrip(prefs);

        using var errors = BindingErrors.Capture();
        var view = new TabletDetailView { DataContext = vm };
        var window = HarnessTests.Show(view);
        errors.AssertNone(nameof(TabletDetailView));

        var mouseTab = view.FindControl<RadioButton>("MouseTab")!;
        Assert.False(mouseTab.IsVisible);

        vm.SelectMovementCommand.Execute("relative");
        Dispatcher.UIThread.RunJobs();
        Assert.True(mouseTab.IsVisible);

        vm.RequestTab(TabletDetailTab.Mouse);
        Dispatcher.UIThread.RunJobs();
        Assert.True(mouseTab.IsChecked);
        Assert.True(view.FindControl<Grid>("MouseSensitivityPanel")!.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void TouchStripTab_ShowsModeCycling_WithItsShortcutAndModes()
    {
        var prefs = new Dictionary<string, string> { [TouchStripModes.AppKey("Huion RTM-500", 0)] = "krita" };
        var (vm, _) = TabletWithAStrip(prefs);
        var chord = new HotkeyChord(KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift, Key.F12);
        vm.TouchStripCycle = new FakeTouchStripCycle { Chord = chord };

        using var errors = BindingErrors.Capture();
        var view = new TabletDetailView { DataContext = vm };
        var window = HarnessTests.Show(view);
        view.FindControl<RadioButton>("WheelsTab")!.IsChecked = true;
        view.FindControl<RadioButton>("WheelCycleSubtab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        errors.AssertNone(nameof(TabletDetailView));

        var text = VisibleText(view).ToList();
        Assert.Contains("MODE CYCLING", text);
        Assert.Contains(chord.Display, text);

        var krita = AppScrollPresets.FindApp("krita")!;
        var ticked = view.GetVisualDescendants().OfType<CheckBox>()
            .Where(c => c.DataContext is TouchStripCycleModeOption && c.IsEffectivelyVisible && c.IsChecked == true)
            .Select(c => (string)c.Content!).ToList();
        Assert.Equal(krita.WheelPairs.Take(3).Select(p => p.Title), ticked);
        window.Close();
    }

    /// <summary>The tray's quick dialog has no shortcut service, so it hides the cycling sub-tab.</summary>
    [AvaloniaFact]
    public void TouchStripTab_HidesModeCycling_WithoutAShortcutService()
    {
        var (vm, _) = TabletWithAStrip(new());

        var view = new TabletDetailView { DataContext = vm };
        var window = HarnessTests.Show(view);
        view.FindControl<RadioButton>("WheelsTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.False(view.FindControl<RadioButton>("WheelCycleSubtab")!.IsVisible);
        Assert.DoesNotContain("MODE CYCLING", VisibleText(view));
        window.Close();
    }

    [AvaloniaFact]
    public void TouchStripTab_UsesRailAndKeepsSwapInVisualizerAcrossSubtabs()
    {
        var (vm, _) = TabletWithAStrip(new());
        using var errors = BindingErrors.Capture();
        var view = new TabletDetailView { DataContext = vm };
        var window = HarnessTests.Show(view);
        view.FindControl<RadioButton>("WheelsTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        errors.AssertNone(nameof(TabletDetailView));

        // Visualizer + Swap stay visible on Bindings.
        var swap = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SwapStripDirectionsButton");
        Assert.True(swap.IsEffectivelyVisible);

        // Switching to App Presets hides Swap-less controls cleanly while keeping Visualizer + Swap visible.
        view.FindControl<RadioButton>("WheelPresetsSubtab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(swap.IsEffectivelyVisible);
        Assert.Contains("APP PRESETS", VisibleText(view));

        // Switching to Motion & Tuning shows Motion-based touch while keeping Visualizer + Swap visible.
        view.FindControl<RadioButton>("WheelTuningSubtab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(swap.IsEffectivelyVisible);
        Assert.Contains("MOTION & TUNING", VisibleText(view));
        window.Close();
    }

    [AvaloniaFact]
    public void AutoSwitchAppsDialog_BindsCleanly_AndTogglesPredefinedApps()
    {
        var vm = new AutoSwitchAppsViewModel("Painting", "Photoshop", "obs64");
        using var errors = BindingErrors.Capture();
        var dialog = new AutoSwitchAppsDialog(vm);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        errors.AssertNone(nameof(AutoSwitchAppsDialog));

        var buttons = dialog.GetVisualDescendants().OfType<Button>().ToList();
        var kritaBtn = buttons.Single(b => Equals(b.Content, "Krita"));
        var photoshopBtn = buttons.Single(b => Equals(b.Content, "Photoshop"));
        var lastAppBtn = buttons.Single(b => Equals(b.Content, "obs64"));

        Assert.NotNull(ButtonIcon.GetData(kritaBtn));
        Assert.NotNull(ButtonIcon.GetData(photoshopBtn));
        Assert.NotNull(ButtonIcon.GetData(lastAppBtn));

        Assert.Contains("selected", photoshopBtn.Classes);
        Assert.DoesNotContain("selected", kritaBtn.Classes);

        kritaBtn.Command!.Execute(kritaBtn.CommandParameter);
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("selected", kritaBtn.Classes);
        Assert.Equal("Photoshop, krita", vm.AppsText);

        var saveBtn = buttons.Single(b => Equals(b.Content, "Save"));
        saveBtn.Command!.Execute(saveBtn.CommandParameter);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Photoshop, krita", vm.Result);
        dialog.Close();
    }

    [AvaloniaFact]
    public void AppIcons_ResolveForAllPresetApps_AndBindOnButtonsAndScrollTabs()
    {
        static Geometry? IconFor(string input) =>
            AppIconConverter.Instance.Convert(
                input, typeof(Geometry), null, CultureInfo.InvariantCulture) as Geometry;

        foreach (var app in ButtonPresets.Apps)
        {
            Assert.NotEqual("IconApplication", AppIconConverter.ResourceKeyFor(app.Key));
            Assert.NotNull(IconFor(app.Key));
        }

        foreach (var app in AppScrollPresets.Apps)
        {
            Assert.NotEqual("IconApplication", AppIconConverter.ResourceKeyFor(app.Key));
            Assert.NotNull(IconFor(app.Key));
        }

        foreach (var app in AppAutoSwitchRules.PredefinedApps)
        {
            Assert.NotEqual("IconApplication", AppIconConverter.ResourceKeyFor(app.RuleName));
            Assert.NotNull(IconFor(app.RuleName));
        }

        Assert.Equal("IconApplication", AppIconConverter.ResourceKeyFor("unknown-app-xyz"));
        Assert.NotNull(IconFor("unknown-app-xyz"));

        var profile = new Profile
        {
            Tablet = "Huion RTM-500",
            OutputMode = TestOtd.Output(),
            BindingSettings = new BindingSettings
            {
                AuxButtons = [null!, null!, null!, null!],
                PenButtons = [null!, null!],
            },
        };
        var settings = new Settings { Profiles = new ProfileCollection { profile } };
        var tabletVm = new TabletDetailViewModel(
            profile,
            settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

        using (var errors = BindingErrors.Capture())
        {
            var tabletView = new TabletDetailView { DataContext = tabletVm };
            var window = HarnessTests.Show(tabletView);
            tabletView.FindControl<RadioButton>("ButtonsTab")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            window.Measure(new Avalonia.Size(1000, 700));
            window.Arrange(new Avalonia.Rect(0, 0, 1000, 700));
            Dispatcher.UIThread.RunJobs();
            errors.AssertNone($"{nameof(TabletDetailView)}.ButtonsTabIcons");

            var tabButtons = tabletView.GetVisualDescendants().OfType<Button>()
                .Where(b => b.DataContext is ButtonAppTabOption).ToList();
            Assert.NotEmpty(tabButtons);
            Assert.All(tabButtons, b => Assert.NotNull(ButtonIcon.GetData(b)));
            var tabletPresetButtons = tabletView.GetVisualDescendants().OfType<Button>()
                .Where(b => b.DataContext is TabletButtonPresetOption).ToList();
            Assert.NotEmpty(tabletPresetButtons);
            window.Close();
        }

        using (var errors = BindingErrors.Capture())
        {
            var penView = new PenDetailView { DataContext = tabletVm };
            var window = HarnessTests.Show(penView);
            penView.FindControl<RadioButton>("ButtonsTab")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            window.Measure(new Avalonia.Size(1000, 700));
            window.Arrange(new Avalonia.Rect(0, 0, 1000, 700));
            Dispatcher.UIThread.RunJobs();
            errors.AssertNone($"{nameof(PenDetailView)}.ButtonsTabPresets");

            var penTabButtons = penView.GetVisualDescendants().OfType<Button>()
                .Where(b => b.DataContext is ButtonAppTabOption).ToList();
            Assert.NotEmpty(penTabButtons);
            Assert.All(penTabButtons, b => Assert.NotNull(ButtonIcon.GetData(b)));
            var penPresetButtons = penView.GetVisualDescendants().OfType<Button>()
                .Where(b => b.DataContext is PenButtonPresetOption).ToList();
            Assert.NotEmpty(penPresetButtons);
            var penPresetsPanel = penView.GetVisualDescendants().OfType<DynamicColumnsPanel>()
                .FirstOrDefault(p => p.Columns == 3);
            Assert.NotNull(penPresetsPanel);
            window.Close();
        }

        var scrollVm = new BindingEditorViewModel(
            new AuxBinding(AuxKind.Scroll, AuxCombo.Unbound, AuxKeyBinding.None, "Up", 240),
            "Clockwise",
            new BindingEditorOptions(AllowMouse: false, AllowScroll: true));
        using (var errors = BindingErrors.Capture())
        {
            var scrollDlg = new BindingEditorDialog { DataContext = scrollVm, Width = 880, Height = 580 };
            scrollDlg.Show();
            scrollDlg.Measure(new Avalonia.Size(880, 580));
            scrollDlg.Arrange(new Avalonia.Rect(0, 0, 880, 580));
            Dispatcher.UIThread.RunJobs();
            errors.AssertNone($"{nameof(BindingEditorDialog)}.ScrollTabIcons");

            var scrollTabButtons = scrollDlg.GetVisualDescendants().OfType<Button>()
                .Where(b => b.DataContext is ScrollAppTabOption).ToList();
            Assert.NotEmpty(scrollTabButtons);
            Assert.All(scrollTabButtons, b => Assert.NotNull(ButtonIcon.GetData(b)));
            scrollDlg.Close();
        }
    }
}
