using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OtdInterop;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// Views rendered against a real view model, with binding diagnostics treated as failures (#741).
///
/// <see cref="ViewLoadTests"/> proves a view can be built; this proves its bindings still reach
/// something. With compiled bindings off, those are different questions: a view whose view model was
/// renamed out from under it loads perfectly and shows nothing.
/// </summary>
public class ViewBindingTests
{
    private static Settings SettingsWith(string tablet) =>
        new() { Profiles = new ProfileCollection { new Profile { OutputMode = Tests.TestOtd.Output(), Tablet = tablet } } };

    /// <summary>
    /// The tablet editor is the largest view in the app and the one the redesign will disturb most —
    /// mapping, pen bindings, dynamics, calibration and hover all bind to one view model.
    /// </summary>
    [AvaloniaFact]
    public void TabletDetailView_BindsAgainstItsViewModel()
    {
        var settings = SettingsWith("Test Tablet");
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(),
            settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            refreshAction: () => Task.FromResult<(Settings?, Profile?)>(
                (settings, settings.Profiles.First())));

        using var errors = BindingErrors.Capture();
        HarnessTests.Show(new TabletDetailView { DataContext = vm });

        errors.AssertNone(nameof(TabletDetailView));
    }

    /// <summary>Each of the editor's tabs, since a tab's content is only realised once selected —
    /// binding errors in an unselected tab would otherwise go unseen.</summary>
    [AvaloniaTheory]
    [InlineData(TabletDetailTab.PenBehavior)]
    [InlineData(TabletDetailTab.DisplayMapping)]
    [InlineData(TabletDetailTab.PenInputs)]
    [InlineData(TabletDetailTab.PenDynamics)]
    [InlineData(TabletDetailTab.PenSmoothing)]
    [InlineData(TabletDetailTab.PenTilt)]
    public void TabletDetailView_BindsOnEveryTab(TabletDetailTab tab)
    {
        var settings = SettingsWith("Test Tablet");
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(),
            settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live),
            refreshAction: () => Task.FromResult<(Settings?, Profile?)>(
                (settings, settings.Profiles.First())));
        // The view consumes the pending tab when it attaches, so ask before showing it.
        vm.RequestTab(tab);

        using var errors = BindingErrors.Capture();
        HarnessTests.Show(new TabletDetailView { DataContext = vm });

        errors.AssertNone($"{nameof(TabletDetailView)} on the {tab} tab");
    }

    /// <summary>A view whose DataContext is the wrong shape entirely. Proves these tests would notice —
    /// the same failure a renamed or split view model produces.</summary>
    [AvaloniaFact]
    public void AViewGivenTheWrongViewModel_IsCaught()
    {
        using var errors = BindingErrors.Capture();
        HarnessTests.Show(new TabletDetailView { DataContext = new { Nothing = "useful" } });

        Assert.NotEmpty(errors.Messages);
    }

    [AvaloniaFact]
    public void BindingEditorDialog_ScrollTab_And_WheelsAndMouseSpeed_BindCleanly()
    {
        var scrollVm = new BindingEditorViewModel(
            new AuxBinding(AuxKind.Scroll, AuxCombo.Unbound, AuxKeyBinding.None, "Up", 240),
            "Clockwise",
            new BindingEditorOptions(AllowMouse: false, AllowScroll: true));
        using (var errors = BindingErrors.Capture())
        {
            var dlg = new BindingEditorDialog { DataContext = scrollVm, Width = 880, Height = 580 };
            dlg.Show();
            dlg.Measure(new Avalonia.Size(880, 580));
            dlg.Arrange(new Avalonia.Rect(0, 0, 880, 580));
            Dispatcher.UIThread.RunJobs();
            Assert.NotEmpty(scrollVm.ScrollAppTabs);
            Assert.NotEmpty(scrollVm.ScrollAppActions);
            Assert.NotEmpty(scrollVm.ScrollSpeedPresets);
            errors.AssertNone($"{nameof(BindingEditorDialog)}.ScrollTab");
            dlg.Close();
        }

        var settings = new Settings
        {
            Profiles = new ProfileCollection
            {
                new Profile
                {
                    Tablet = "Huion RTM-500",
                    OutputMode = new PluginSettingStore("VoiDPlugins.OutputMode.WinInkRelativeMode")
                    {
                        Path = "VoiDPlugins.OutputMode.WinInkRelativeMode",
                    },
                    RelativeModeSettings = RelativeModeSettings.GetDefaults(),
                    BindingSettings = new BindingSettings
                    {
                        AuxButtons = [null!, null!, null!, null!],
                        PenButtons = [null!, null!],
                        WheelBindings =
                        [
                            new WheelBindingSettings
                            {
                                StepSize = 45,
                                ClockwiseActivationThreshold = 45,
                                CounterClockwiseActivationThreshold = 45,
                                ClockwiseRotation = AuxKeyBinding.MakeScrollBinding("Down", 240),
                                CounterClockwiseRotation = AuxKeyBinding.MakeScrollBinding("Up", 240),
                            },
                        ],
                    },
                },
            },
        };
        var vm = new TabletDetailViewModel(
            settings.Profiles.First(),
            settings,
            applyAction: _ => Task.FromResult(SettingsApplyOutcome.Live));

        using (var errors = BindingErrors.Capture())
        {
            var penView = new PenDetailView { DataContext = vm };
            var penWin = HarnessTests.Show(penView);
            Assert.NotEmpty(vm.RelativeSensitivityPresets);
            errors.AssertNone($"{nameof(PenDetailView)}.RelativeMode");
            penWin.Close();
        }

        using (var errors = BindingErrors.Capture())
        {
            var tabletView = new TabletDetailView { DataContext = vm };
            var tabletWin = HarnessTests.Show(tabletView);
            tabletView.FindControl<RadioButton>("ButtonsTab")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.NotEmpty(vm.TabletButtonAppTabs);
            Assert.NotEmpty(vm.TabletButtonPresets);
            tabletView.FindControl<RadioButton>("WheelsTab")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.NotEmpty(vm.Wheels[0].AppTabs);
            Assert.NotEmpty(vm.Wheels[0].AppPairPresets);
            tabletView.FindControl<RadioButton>("WheelPresetsSubtab")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            tabletView.FindControl<RadioButton>("WheelTuningSubtab")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            vm.Wheels[0].MotionTouchEnabled = true;
            Dispatcher.UIThread.RunJobs();
            var motionCheck = tabletView.GetVisualDescendants()
                .OfType<CheckBox>()
                .Single(c => Equals(c.Content, "Motion-based touch"));
            Assert.True(motionCheck.IsChecked);
            errors.AssertNone($"{nameof(TabletDetailView)}.ButtonsAndTouchStrip");
            tabletWin.Close();
        }

        using (var errors = BindingErrors.Capture())
        {
            var penBtns = new PenButtonsView { DataContext = vm };
            var penBtnsWin = HarnessTests.Show(penBtns);
            Assert.NotEmpty(vm.PenButtonAppTabs);
            Assert.NotEmpty(vm.PenButtonPresets);
            errors.AssertNone($"{nameof(PenButtonsView)}.Presets");
            penBtnsWin.Close();
        }
    }

    [AvaloniaFact]
    public void StartupView_BindsCleanly_OnCurrentPlatform()
    {
        var vm = new StartupViewModel();
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            Assert.True(vm.StartupSupported);
        }

        using var errors = BindingErrors.Capture();
        var view = new StartupView { DataContext = vm };
        var win = HarnessTests.Show(view);
        errors.AssertNone(nameof(StartupView));
        win.Close();
    }
}
