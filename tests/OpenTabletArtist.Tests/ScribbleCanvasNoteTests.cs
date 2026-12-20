using System;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// What the Scribble canvas says when it cannot paint. It names the cause that is true: no tablet, Mouse-like
/// movement, or neither. Before, one long note about "an Absolute output mode" covered all three, so an
/// unplugged tablet whose movement was already Normal (Absolute) was told to change a setting that was fine.
/// </summary>
public class ScribbleCanvasNoteTests
{
    private const string Absolute = "OpenTabletDriver.Desktop.Output.AbsoluteMode";
    private const string Relative = "OpenTabletDriver.Desktop.Output.RelativeMode";

    private const string PenPointer = OtdHealth.PenOutput.PenPointerModePath;

    private sealed class NoopDebugSession : IDaemonDebugSession
    {
#pragma warning disable CS0067 // not exercised by these tests
        public event Action<JObject>? DeviceReport;
#pragma warning restore CS0067
        public Task SetTabletDebugAsync(bool enabled) => Task.CompletedTask;
    }

    private static ProfileItem Item(string mode, bool detected) =>
        new(new Profile { Tablet = "Wacom PTK-470", OutputMode = new PluginSettingStore(mode) { Path = mode } },
            IsDetected: detected, LastSeen: null);

    private static TestViewModel Scribble(ProfileItem item)
    {
        var data = new FakeDeviceData { Profiles = [item] };
        var vm = new TestViewModel(new NoopDebugSession(), data);
        data.RaiseDataLoaded();
        return vm;
    }

    /// <summary>The reported case: the tablet is unplugged and its movement is Normal (Absolute). The mode is
    /// not what stops the canvas, so the note must not talk about it.</summary>
    [Fact]
    public void NoTablet_SaysToConnectIt_EvenWhenTheRememberedMovementIsAbsolute()
    {
        using var vm = Scribble(Item(Absolute, detected: false));

        Assert.True(vm.DriverCanvasDisabled);
        Assert.Equal(TestViewModel.NoTabletNote, vm.DriverDisabledNote);
    }

    [Fact]
    public void NoTablet_SaysToConnectIt_WhenTheRememberedMovementIsRelative()
    {
        using var vm = Scribble(Item(Relative, detected: false));

        Assert.Equal(TestViewModel.NoTabletNote, vm.DriverDisabledNote);
    }

    /// <summary>Connected with Relative (Mouse-like) movement: Scribble enables pointer-position mode
    /// paired with driver pressure and tilt instead of blocking the canvas.</summary>
    [Fact]
    public void MouseLikeMovement_EnablesScribbleUsingPointerPosition()
    {
        using var vm = Scribble(Item(Relative, detected: true));

        Assert.False(vm.DriverCanvasDisabled);
        Assert.False(vm.DriverPositioned);
        Assert.True(vm.UsesPointerPosition);
        Assert.Equal(string.Empty, vm.DriverDisabledNote);
    }

    /// <summary>Connected and already Normal, but the tablet's size is not known: a setting would not help, so
    /// the note must not send the artist to one.</summary>
    [Fact]
    public void ConnectedAndAbsolute_ButUnmappable_DoesNotBlameTheMovementSetting()
    {
        using var vm = Scribble(Item(Absolute, detected: true));

        Assert.True(vm.DriverCanvasDisabled);
        Assert.Equal(TestViewModel.CannotMapNote, vm.DriverDisabledNote);
        Assert.DoesNotContain("Mouse-like", vm.DriverDisabledNote);
    }

    /// <summary>Windows Pen Pointer is absolute, though its type name does not say so.</summary>
    [Fact]
    public void WindowsPenPointer_IsNotCalledMouseLike()
    {
        using var vm = Scribble(Item(PenPointer, detected: true));

        Assert.Equal(TestViewModel.CannotMapNote, vm.DriverDisabledNote);
    }

    /// <summary>With the tablet's size known, every absolute mode paints, Windows Pen Pointer included.</summary>
    [Theory]
    [InlineData(Absolute, true)]
    [InlineData(OtdHealth.PenOutput.WinInkAbsoluteModePath, true)]
    [InlineData(PenPointer, true)]
    [InlineData(Relative, false)]
    [InlineData(OtdHealth.PenOutput.WinInkRelativeModePath, false)]
    public void TheCanvasPaints_InEveryAbsoluteMode(string mode, bool paints)
    {
        var item = Item(mode, detected: true);
        item.Profile.AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Tablet = new AreaSettings { Width = 100, Height = 50, X = 50, Y = 25 },
            Display = new AreaSettings { Width = 1920, Height = 1080, X = 960, Y = 540 },
        };
        var data = new FakeDeviceData
        {
            Profiles = [item],
            Tablets = JArray.Parse("""
                [{"Properties":{"Name":"Wacom PTK-470","Specifications":{"Digitizer":
                  {"Width":100,"Height":50,"MaxX":10000,"MaxY":5000}}}}]
                """),
        };
        using var vm = new TestViewModel(new NoopDebugSession(), data);
        data.RaiseDataLoaded();

        Assert.Equal(paints, vm.DriverPositioned);
        Assert.Equal(paints, vm.MapRawToDesktop(5000, 2500) != null);
    }

    /// <summary>The note follows the tablet: plug it in and the "connect" note turns pointer-position mode on.</summary>
    [Fact]
    public void TheNote_FollowsTheTablet_WhenItIsPluggedIn()
    {
        var data = new FakeDeviceData { Profiles = [Item(Relative, detected: false)] };
        using var vm = new TestViewModel(new NoopDebugSession(), data);
        data.RaiseDataLoaded();
        Assert.True(vm.DriverCanvasDisabled);
        Assert.Equal(TestViewModel.NoTabletNote, vm.DriverDisabledNote);
        var changed = false;
        vm.PropertyChanged += (_, e) => changed |= e.PropertyName == nameof(TestViewModel.DriverCanvasDisabled);

        data.Profiles = [Item(Relative, detected: true)];
        data.RaiseDataLoaded();

        Assert.True(changed, "DriverCanvasDisabled did not announce that it changed");
        Assert.False(vm.DriverCanvasDisabled);
        Assert.True(vm.UsesPointerPosition);
    }

    [Fact]
    public void LinuxArtistMode_IsRecognizedAsAbsolute_NotMouseLike()
    {
        using var vm = Scribble(Item(OutputModePaths.LinuxArtistModePath, detected: true));

        Assert.Equal(TestViewModel.CannotMapNote, vm.DriverDisabledNote);
        Assert.DoesNotContain("Mouse-like", vm.DriverDisabledNote);
    }

    [Fact]
    public void WinInkRelativeMode_EnablesScribbleUsingPointerPosition()
    {
        using var vm = Scribble(Item(OutputModePaths.WinInkRelativeModePath, detected: true));

        Assert.False(vm.DriverCanvasDisabled);
        Assert.True(vm.UsesPointerPosition);
    }
}
