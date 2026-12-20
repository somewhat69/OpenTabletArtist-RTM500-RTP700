using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OtdHealth;
using OtdHealth.Collector;
using Xunit;

namespace OpenTabletArtist.Tests;

public class WindowsArm64PenPointerTests : IDisposable
{
    private readonly string _dir;

    public WindowsArm64PenPointerTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "ota-arm64-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort temp cleanup */ }
    }

    private void Write(string relative, string content)
    {
        var path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void OutputModePaths_RecognizesAndSelectsWindowsPenPointerForArm64()
    {
        Assert.True(OutputModePaths.IsAbsolute(OutputModePaths.WindowsPenPointerModePath));
        Assert.True(OutputModePaths.IsWindowsPenPointer(OutputModePaths.WindowsPenPointerModePath));
        Assert.True(OutputModePaths.IsWindowsPenOutput(OutputModePaths.WindowsPenPointerModePath));
        Assert.True(PenOutput.IsPenOutput(OutputModePaths.WindowsPenPointerModePath));

        Assert.Equal(
            OutputModePaths.WindowsPenPointerModePath,
            OutputModePaths.PreferredMode(absolute: true, disableWinInk: false, isWindows: true, isLinux: false, preferPenPointer: true));
        Assert.Equal(
            OutputModePaths.NativeRelativeModePath,
            OutputModePaths.PreferredMode(absolute: false, disableWinInk: false, isWindows: true, isLinux: false, preferPenPointer: true));
    }

    [Fact]
    public void PenBehaviorRestore_SelectsWindowsPenPointerWhenPreferred()
    {
        var profile = new Profile
        {
            Tablet = "Huion RTM-500",
            OutputMode = new PluginSettingStore(typeof(object), true) { Path = OutputModePaths.NativeAbsoluteModePath },
        };

        bool changed = PenBehaviorRestore.ToRecommended(profile, isWindows: true, preferPenPointer: true);

        Assert.True(changed);
        Assert.Equal(OutputModePaths.WindowsPenPointerModePath, profile.OutputMode.Path);
        Assert.False(PenBehaviorRestore.ToRecommended(profile, isWindows: true, preferPenPointer: true));
    }

    [Fact]
    public void BundleVerification_Arm64RequiresWindowsPenPointer_WithoutVMulti()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Daemon"));
        File.Copy(typeof(OpenTabletDriver.Desktop.AppInfo).Assembly.Location,
            Path.Combine(_dir, "Daemon", DaemonExePaths.DaemonExeName), overwrite: true);
        Write(Path.Combine("BundledPlugins", "OpenTabletArtistDynamics", "OpenTabletArtist.Dynamics.dll"), "dll");

        var otd = PenOutputPluginService.OtdVersion;
        Write(Path.Combine("BundledPlugins", "WindowsPenPointer", "metadata.json"),
            $$"""{"Name":"Windows Pen Pointer","Owner":"Kuuuube","Description":"d","PluginVersion":"0.5.6.1","SupportedDriverVersion":"{{otd.Major}}.{{otd.Minor}}.0"}""");
        Write(Path.Combine("BundledPlugins", "WindowsPenPointer", "WindowsPenPointer.dll"), "dll");

        var checks = BundleVerification.Run(_dir, requireWindowsComponents: true, requireWindowsArm64: true);

        Assert.Contains(checks, c => c.Name == "Windows Pen Pointer plugin" && c.Ok);
        Assert.DoesNotContain(checks, c => c.Name.Contains("VMulti", StringComparison.OrdinalIgnoreCase));
        Assert.All(checks, c => Assert.True(c.Ok, $"{c.Name} failed: {c.Detail}"));
    }

    [Fact]
    public void BundledInstallerAndCollector_SupportWindowsPenPointerDirectory()
    {
        var pluginsDir = Path.Combine(_dir, "plugins");
        var otd = PenOutputPluginService.OtdVersion;
        Write(Path.Combine("BundledPlugins", "WindowsPenPointer", "metadata.json"),
            $$"""{"Name":"Windows Pen Pointer","Owner":"Kuuuube","Description":"d","PluginVersion":"0.5.6.1","SupportedDriverVersion":"{{otd.Major}}.{{otd.Minor}}.0"}""");
        Write(Path.Combine("BundledPlugins", "WindowsPenPointer", "WindowsPenPointer.dll"), "dll");

        var outcome = BundledPluginSync.CopyBundled(
            _dir, pluginsDir, PenOutputBackend.PenPointer, (_, _) => { }, otd);

        Assert.Equal(BundledPluginSync.CopyOutcome.Installed, outcome);
        var installed = FileProbes.ReadPlugin(pluginsDir, PenOutput.PluginFolder(PenOutputBackend.PenPointer));
        Assert.NotNull(installed);
        Assert.Equal("Windows Pen Pointer", installed.Name);

        var obs = FileProbes.PenOutputPlugin(pluginsDir, otd.ToString(), WindowsPenOutput.WindowsPenPointerPluginName);
        Assert.Equal(new InkObservation(true, false), obs);
    }

    [Fact]
    public void ProfileInspector_TreatsWindowsPenPointerAsValidWindowsPenOutput()
    {
        var profile = new Profile
        {
            Tablet = "Huion RTP-700",
            OutputMode = new PluginSettingStore(typeof(object), true) { Path = OutputModePaths.WindowsPenPointerModePath },
        };
        var item = ProfileInspector.Identify([(profile, true)])[0];
        var snapshot = ProfileInspector.Read(item, [new DisplayBounds(0, 0, 1920, 1080)],
            new HashSet<string>(), new HealthPolicy());

        Assert.True(snapshot.OutputModeIsPenPointer);
    }

    [Fact]
    public void VMultiViewModel_OnWindowsArm64_HidesInstallAndSaysNotNeeded()
    {
        var monitor = new DriverConflictMonitor();
        using var health = new HealthService(new FakeConnectionState(), new FakeDeviceData(), monitor,
            _ => Task.FromResult<HealthAnalysisReport>(null!));
        using var vm = new VMultiViewModel(new FakeDialogService(), health, isWindowsArm64: true);

        Assert.Contains("ARM64", vm.VmultiMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(vm.ShowInstallButton);
        Assert.False(vm.ShowUninstallButton);
        Assert.False(vm.ShowNotInstalledNote);
    }

    [Fact]
    public void BundledWindowsPenPointerVersion_IsNotDowngradedByUpstream()
    {
        Assert.False(BundledPluginPolicy.IsUntested(new Version("0.5.6.1"), new Version("0.5.6.1")));
        Assert.Equal(BundledPluginAction.None,
            BundledPluginPolicy.Decide(new Version("0.5.6.1"), new Version("0.5.6.1"), new Version("0.5.6.1")));
    }

    [Fact]
    public void RotationNoteFor_UnlocksOnlyWhenBothApiAndTabletSupportRotation()
    {
        Assert.Equal("", TabletDetailViewModel.RotationNoteFor(WindowsPenOutput.WindowsPenPointerModePath, onWindows: true, tabletSupportsRotation: true));
        Assert.Contains("Not supported on this pen tablet", TabletDetailViewModel.RotationNoteFor(WindowsPenOutput.WindowsPenPointerModePath, onWindows: true, tabletSupportsRotation: false));
        Assert.Contains("Not supported on this pen tablet", TabletDetailViewModel.RotationNoteFor(OutputModePaths.LinuxArtistModePath, onWindows: false, tabletSupportsRotation: false));
        Assert.Contains("Not supported on this pen tablet", TabletDetailViewModel.RotationNoteFor(WindowsPenOutput.WinInkAbsoluteModePath, onWindows: true, tabletSupportsRotation: false));
        Assert.Contains("mouse", TabletDetailViewModel.RotationNoteFor(OutputModePaths.NativeAbsoluteModePath, onWindows: true, tabletSupportsRotation: true));
        Assert.Equal("", TabletDetailViewModel.RotationNoteFor(OutputModePaths.LinuxArtistModePath, onWindows: false, tabletSupportsRotation: true));
    }

    [Fact]
    public void TabletSupportsRotationFor_ReadsCatalogAndLiveSpecs()
    {
        Assert.False(TabletDetailViewModel.TabletSupportsRotationFor(null, "Huion RTM-500"));
        Assert.False(TabletDetailViewModel.TabletSupportsRotationFor(null, "Huion RTP-700"));
        Assert.True(TabletDetailViewModel.TabletSupportsRotationFor(null, "Wacom PTH-660"));
        Assert.Null(TabletDetailViewModel.TabletSupportsRotationFor(null, "Test Tablet"));

        var liveTablets = Newtonsoft.Json.Linq.JArray.Parse("""
            [
              { "Name": "Huion RTP-700", "Specifications": { "Pen": { "MaxPressure": 8191, "ButtonCount": 2 } } },
              { "Name": "Custom Pen Tablet", "Specifications": { "Pen": { "MaxPressure": 8191, "MinRotation": -899, "MaxRotation": 900, "ButtonCount": 2 } } }
            ]
            """);
        Assert.False(TabletDetailViewModel.TabletSupportsRotationFor(liveTablets, "Huion RTP-700"));
        Assert.True(TabletDetailViewModel.TabletSupportsRotationFor(liveTablets, "Custom Pen Tablet"));
    }

    [Fact]
    public void TabletDetailViewModel_DisablesRotationWhenTabletDoesNotSupportIt_EvenUnderProperApi()
    {
        var profile = new Profile
        {
            Tablet = "Huion RTP-700",
            OutputMode = new PluginSettingStore(WindowsPenOutput.WindowsPenPointerModePath) { Path = WindowsPenOutput.WindowsPenPointerModePath },
        };
        var settings = new OpenTabletDriver.Desktop.Settings
        {
            Profiles = new OpenTabletDriver.Desktop.Profiles.ProfileCollection { profile },
        };
        using var vm = new TabletDetailViewModel(profile, settings);

        Assert.False(vm.TabletSupportsRotation);
        Assert.False(vm.RotationAvailable);
        Assert.Contains("Not supported on this pen tablet", vm.RotationNote);
        Assert.False(vm.TabletSupportsEraser);
        Assert.Null(vm.PenEraserRow);
        Assert.Single(vm.PenEnds);
        Assert.Equal("tip", vm.PenEndsTabTitle);
    }

    [Fact]
    public void TabletSupportsEraserFor_ReadsCatalogParsers()
    {
        Assert.False(TabletDetailViewModel.TabletSupportsEraserFor(null, "Huion RTM-500"));
        Assert.False(TabletDetailViewModel.TabletSupportsEraserFor(null, "Huion RTP-700"));
        Assert.True(TabletDetailViewModel.TabletSupportsEraserFor(null, "Wacom PTH-660"));
        Assert.Null(TabletDetailViewModel.TabletSupportsEraserFor(null, "Test Tablet"));
    }

    [Fact]
    public void PreferredMode_ResolvesBothWindowsInkAndPenPointer_OnWindows()
    {
        Assert.Equal(
            WindowsPenOutput.WinInkAbsoluteModePath,
            OutputModePaths.PreferredMode(absolute: true, disableWinInk: false, isWindows: true, isLinux: false, preferPenPointer: false));
        Assert.Equal(
            WindowsPenOutput.WindowsPenPointerModePath,
            OutputModePaths.PreferredMode(absolute: true, disableWinInk: false, isWindows: true, isLinux: false, preferPenPointer: true));
    }

    [Fact]
    public async Task SelectPenOutputCommand_SwitchesBetweenWindowsInkAndPenPointer()
    {
        if (!OperatingSystem.IsWindows()) return;
        var profile = new Profile
        {
            Tablet = "Wacom PTH-660",
            OutputMode = new PluginSettingStore(WindowsPenOutput.WinInkAbsoluteModePath) { Path = WindowsPenOutput.WinInkAbsoluteModePath },
        };
        var settings = new OpenTabletDriver.Desktop.Settings
        {
            Profiles = new OpenTabletDriver.Desktop.Profiles.ProfileCollection { profile },
        };
        var applied = new List<string?>();
        using var vm = new TabletDetailViewModel(profile, settings, applyAction: s =>
        {
            applied.Add(s.Profiles[0].OutputMode?.Path);
            return Task.FromResult(OtdInterop.SettingsApplyOutcome.Live);
        });

        Assert.Equal("winink", vm.SelectedPenOutput.Key);
        vm.SelectPenOutputCommand.Execute("penpointer");
        await vm.FlushPendingEditsAsync();
        Assert.Equal(WindowsPenOutput.WindowsPenPointerModePath, applied[^1]);
        Assert.Equal(WindowsPenOutput.WindowsPenPointerModePath, vm.OutputModePath);
        Assert.Equal("penpointer", vm.SelectedPenOutput.Key);
        Assert.True(vm.RotationAvailable);

        vm.SelectPenOutputCommand.Execute("winink");
        await vm.FlushPendingEditsAsync();
        Assert.Equal(WindowsPenOutput.WinInkAbsoluteModePath, applied[^1]);
        Assert.Equal("winink", vm.SelectedPenOutput.Key);
    }
}
