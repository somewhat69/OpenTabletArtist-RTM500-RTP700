using System.Linq;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using Xunit;

namespace OpenTabletArtist.Tests;

public class LeftHandedFlipTests
{
    private static AuxBinding Key(string key) =>
        new(AuxKind.Keyboard, new AuxCombo(false, false, false, key), AuxKeyBinding.None, AuxKeyBinding.None);

    private static string? KeyOf(PluginSettingStore? store) =>
        store is null ? null : AuxKeyBinding.ReadBinding(store)?.Combo.Key;

    private static Profile NewProfile(float rotation = 0, float x = 80, float y = 50, params string?[] keys)
    {
        var bindings = new BindingSettings();
        foreach (var key in keys)
            bindings.AuxButtons.Add(key is null ? null : AuxKeyBinding.MakeBinding(Key(key)));
        bindings.WheelBindings.Add(new WheelBindingSettings
        {
            CounterClockwiseRotation = AuxKeyBinding.MakeBinding(Key("RightBracket")), // slide down
            CounterClockwiseActivationThreshold = 10,
            ClockwiseRotation = AuxKeyBinding.MakeBinding(Key("LeftBracket")),         // slide up
            ClockwiseActivationThreshold = 25,
        });
        return new Profile
        {
            Tablet = "Huion RTP-700",
            OutputMode = TestOtd.Output(),
            BindingSettings = bindings,
            AbsoluteModeSettings = new AbsoluteModeSettings
            {
                Display = new AreaSettings(),
                Tablet = new AreaSettings { Width = 160, Height = 100, X = x, Y = y, Rotation = rotation },
            },
        };
    }

    [Theory]
    [InlineData(0f, 180)]
    [InlineData(180f, 0)]
    [InlineData(90f, 270)]     // a portrait tablet turns round to the other portrait
    [InlineData(270f, 90)]
    [InlineData(-90f, 90)]
    [InlineData(359.6f, 180)]
    public void Flipped_TurnsTheAreaHalfWayRound(float rotation, int expected)
        => Assert.Equal(expected, LeftHandedFlip.Flipped(rotation));

    [Fact]
    public void Apply_TurnsTheArea_ReversesTheKeys_AndInvertsTheStrip()
    {
        var profile = NewProfile(0, 80, 50, "A", "B", null, "D");

        Assert.True(LeftHandedFlip.Apply(profile, (160f, 100f), reverseKeys: true, invertStrip: true));

        Assert.Equal(180, profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.Equal(new[] { "D", null, "B", "A" }, profile.BindingSettings.AuxButtons.Select(KeyOf));
        var strip = profile.BindingSettings.WheelBindings[0];
        Assert.Equal("LeftBracket", KeyOf(strip.CounterClockwiseRotation));
        Assert.Equal("RightBracket", KeyOf(strip.ClockwiseRotation));
        // A direction's sensitivity belongs with its binding.
        Assert.Equal(25, strip.CounterClockwiseActivationThreshold);
        Assert.Equal(10, strip.ClockwiseActivationThreshold);
    }

    [Fact]
    public void Apply_OnlyDoesThePartsAskedFor()
    {
        var profile = NewProfile(0, 80, 50, "A", "B", "C");

        LeftHandedFlip.Apply(profile, (160f, 100f), reverseKeys: false, invertStrip: false);

        Assert.Equal(180, profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.Equal(new[] { "A", "B", "C" }, profile.BindingSettings.AuxButtons.Select(KeyOf));
        Assert.Equal("RightBracket", KeyOf(profile.BindingSettings.WheelBindings[0].CounterClockwiseRotation));
    }

    /// <summary>An area drawn in one corner of the surface is under the opposite corner once the tablet
    /// is turned, so it must move there to stay where the artist's hand expects it.</summary>
    [Fact]
    public void Apply_CarriesAnOffCentreAreaToTheOppositeCorner()
    {
        var profile = NewProfile(0, x: 120, y: 75); // an 80×50 area's centre, in the bottom-right
        profile.AbsoluteModeSettings.Tablet.Width = 80;
        profile.AbsoluteModeSettings.Tablet.Height = 50;

        LeftHandedFlip.Apply(profile, (160f, 100f), reverseKeys: false, invertStrip: false);

        Assert.Equal(40, profile.AbsoluteModeSettings.Tablet.X);
        Assert.Equal(25, profile.AbsoluteModeSettings.Tablet.Y);
    }

    [Fact]
    public void Apply_WithoutTheSurfaceSize_TurnsTheAreaWhereItIs()
    {
        var profile = NewProfile(0, x: 120, y: 75);

        LeftHandedFlip.Apply(profile, digitizer: null, reverseKeys: false, invertStrip: false);

        Assert.Equal(180, profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.Equal(120, profile.AbsoluteModeSettings.Tablet.X);
        Assert.Equal(75, profile.AbsoluteModeSettings.Tablet.Y);
    }

    /// <summary>The same flip twice is no flip, which is what lets one switch turn the mode on and off.</summary>
    [Fact]
    public void Apply_Twice_RestoresTheProfile()
    {
        var profile = NewProfile(90, 120, 75, "A", null, "C", "D", "E");

        LeftHandedFlip.Apply(profile, (160f, 100f), reverseKeys: true, invertStrip: true);
        LeftHandedFlip.Apply(profile, (160f, 100f), reverseKeys: true, invertStrip: true);

        Assert.Equal(90, profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.Equal(120, profile.AbsoluteModeSettings.Tablet.X);
        Assert.Equal(75, profile.AbsoluteModeSettings.Tablet.Y);
        Assert.Equal(new[] { "A", null, "C", "D", "E" }, profile.BindingSettings.AuxButtons.Select(KeyOf));
        var strip = profile.BindingSettings.WheelBindings[0];
        Assert.Equal("RightBracket", KeyOf(strip.CounterClockwiseRotation));
        Assert.Equal(10, strip.CounterClockwiseActivationThreshold);
    }

    [Fact]
    public void Apply_ChangesNothing_WithoutAnAbsoluteArea()
    {
        var profile = NewProfile(0, 80, 50, "A", "B");
        profile.AbsoluteModeSettings.Tablet = null!;

        Assert.False(LeftHandedFlip.Apply(profile, (160f, 100f), reverseKeys: true, invertStrip: true));

        Assert.Equal(new[] { "A", "B" }, profile.BindingSettings.AuxButtons.Select(KeyOf));
    }

    [Fact]
    public void Apply_WithoutRotating_LeavesAreaAndCenterAlone()
    {
        var profile = NewProfile(180, x: 120, y: 75, "A", "B", "C", "D");

        Assert.True(LeftHandedFlip.Apply(profile, (160f, 100f), reverseKeys: true, invertStrip: false, rotateArea: false));

        Assert.Equal(180, profile.AbsoluteModeSettings.Tablet.Rotation);
        Assert.Equal(120, profile.AbsoluteModeSettings.Tablet.X);
        Assert.Equal(75, profile.AbsoluteModeSettings.Tablet.Y);
        Assert.Equal(new[] { "D", "C", "B", "A" }, profile.BindingSettings.AuxButtons.Select(KeyOf));
        Assert.Equal("RightBracket", KeyOf(profile.BindingSettings.WheelBindings[0].CounterClockwiseRotation));
    }

    [Fact]
    public void ShouldFlipOnEnable_Keeps180_AndFlipsOtherRotations()
    {
        Assert.True(LeftHandedFlip.ShouldFlipOnEnable(0f));
        Assert.False(LeftHandedFlip.ShouldFlipOnEnable(180f));
        Assert.True(LeftHandedFlip.ShouldFlipOnEnable(90f));
        Assert.True(LeftHandedFlip.ShouldFlipOnEnable(270f));
    }

    [Fact]
    public void State_RoundTrips_AndRejectsNonsense()
    {
        var state = new LeftHandedFlip.State(270, KeysReversed: true, StripInverted: false);

        Assert.Equal("270|1|0", LeftHandedFlip.FormatState(state));
        Assert.Equal(state, LeftHandedFlip.ParseState("270|1|0"));

        var kept180 = new LeftHandedFlip.State(180, KeysReversed: false, StripInverted: true, RotationFlipped: false);
        Assert.Equal("180|0|1|0", LeftHandedFlip.FormatState(kept180));
        Assert.Equal(kept180, LeftHandedFlip.ParseState("180|0|1|0"));

        Assert.Null(LeftHandedFlip.ParseState(null));
        Assert.Null(LeftHandedFlip.ParseState("true"));
        Assert.Null(LeftHandedFlip.ParseState("half|1|1"));
    }
}

public class ExpressKeyHudTests
{
    [Fact]
    public void NewlyPressed_ReportsOnlyButtonsThatWentDown()
    {
        Assert.Equal([1], ExpressKeyHud.NewlyPressed([false, false, false], [false, true, false]));
        Assert.Empty(ExpressKeyHud.NewlyPressed([false, true, false], [false, true, false])); // still held
        Assert.Empty(ExpressKeyHud.NewlyPressed([false, true, false], [false, false, false])); // released
        Assert.Equal([0, 2], ExpressKeyHud.NewlyPressed([false, true, false], [true, true, true]));
    }

    /// <summary>The first report after the stream starts has nothing to compare with. A button already
    /// held then is announced once, not on every report that follows.</summary>
    [Fact]
    public void NewlyPressed_WithNoEarlierReport_TreatsEveryButtonAsUp()
    {
        Assert.Equal([2], ExpressKeyHud.NewlyPressed(null, [false, false, true]));
        Assert.Equal([3], ExpressKeyHud.NewlyPressed([true, false], [true, false, false, true])); // a longer report
    }

    [Fact]
    public void Describe_NamesTheButton_AndWhatItDoes()
    {
        var bindings = new BindingSettings();
        bindings.AuxButtons.Add(AuxKeyBinding.MakeBinding(
            new AuxBinding(AuxKind.Keyboard, new AuxCombo(true, false, false, "Z"), AuxKeyBinding.None, AuxKeyBinding.None)));
        bindings.AuxButtons.Add(null);
        var profile = new Profile { Tablet = "T", OutputMode = TestOtd.Output(), BindingSettings = bindings };

        var bound = ExpressKeyHud.Describe(profile, 0);
        Assert.StartsWith("B1  ", bound);
        Assert.Contains("Ctrl", bound);
        Assert.Contains("Z", bound);
        Assert.Equal("B2", ExpressKeyHud.Describe(profile, 1));   // nothing on it: still says which one
        Assert.Equal("B9", ExpressKeyHud.Describe(profile, 8));   // past what the profile knows
        Assert.Equal("B1", ExpressKeyHud.Describe(null, 0));
    }
}
