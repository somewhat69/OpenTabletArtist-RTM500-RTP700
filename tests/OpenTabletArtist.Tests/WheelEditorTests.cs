using System.Collections.Generic;
using System.Threading.Tasks;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

public class WheelEditorTests
{
    private static ButtonBinding Row(string label) =>
        new(0, AuxBinding.Unbound, isOtherBinding: false, otherLabel: "", canEdit: false,
            applyBinding: null, label: label);

    private static WheelEditor MakeEditor(double? stepSizeDegrees = 30,
        System.Func<int, bool, double, Task>? applyThreshold = null)
    {
        var cw = Row("Clockwise");
        var ccw = Row("Counter-clockwise");
        return new WheelEditor(
            wheelIndex: 0,
            title: "Wheel",
            showTitle: false,
            clockwise: cw,
            counterClockwise: ccw,
            buttons: new List<ButtonBinding>(),
            clockwiseThreshold: 30,
            counterClockwiseThreshold: 30,
            stepSizeDegrees: stepSizeDegrees,
            applyThreshold: applyThreshold);
    }

    [Fact]
    public void OnRelativeDelta_Negative_FlashesClockwise()
    {
        var editor = MakeEditor();
        editor.OnRelativeDelta(-1);
        Assert.True(editor.Clockwise.IsPressed);
        Assert.False(editor.CounterClockwise.IsPressed);
    }

    [Fact]
    public void OnRelativeDelta_Positive_FlashesCounterClockwise()
    {
        var editor = MakeEditor();
        editor.OnRelativeDelta(1);
        Assert.False(editor.Clockwise.IsPressed);
        Assert.True(editor.CounterClockwise.IsPressed);
    }

    [Fact]
    public void OnRelativeDelta_AccumulatesSyntheticPosition()
    {
        var editor = MakeEditor(stepSizeDegrees: 15); // 24 steps per turn (e.g. Wacom PTK-670)
        Assert.Null(editor.LivePosition);             // no position until the wheel moves
        editor.OnRelativeDelta(6);                    // reversed: -6 steps wraps to 18/24
        Assert.Equal(0.75, editor.LivePosition!.Value, 3);
    }

    [Fact]
    public void OnRelativeDelta_OppositeDirection_AccumulatesOtherWay()
    {
        var editor = MakeEditor(stepSizeDegrees: 15); // 24 steps per turn
        editor.OnRelativeDelta(-6);                   // reversed: +6 steps → 6/24
        Assert.Equal(0.25, editor.LivePosition!.Value, 3);
    }

    [Fact]
    public void OnRelativeDelta_WithoutStepInfo_LeavesPositionNull()
    {
        var editor = MakeEditor(stepSizeDegrees: null); // steps/turn unknown → no synthetic position
        editor.OnRelativeDelta(3);
        Assert.Null(editor.LivePosition);
        Assert.True(editor.CounterClockwise.IsPressed); // still flashes direction
    }

    [Fact]
    public void OnAbsolutePosition_WrappedDelta_FlashesMatchingDirection()
    {
        var editor = MakeEditor(stepSizeDegrees: 30); // 12 steps per turn
        editor.OnAbsolutePosition(0);   // seed
        editor.OnAbsolutePosition(3);   // +3 steps → OTD positive delta → physical CCW flash
        Assert.True(editor.CounterClockwise.IsPressed);
    }

    [Fact]
    public void WheelGauge_MapToTrack_AlignsDiscreteStepsToEndpointTicks()
    {
        Assert.Equal(0.0, OpenTabletArtist.Controls.WheelGauge.MapToTrack(0.0 / 8.0, 8), 5);
        Assert.Equal(1.0 / 7.0, OpenTabletArtist.Controls.WheelGauge.MapToTrack(1.0 / 8.0, 8), 5);
        Assert.Equal(6.0 / 7.0, OpenTabletArtist.Controls.WheelGauge.MapToTrack(6.0 / 8.0, 8), 5);
        Assert.Equal(1.0, OpenTabletArtist.Controls.WheelGauge.MapToTrack(7.0 / 8.0, 8), 5);
    }

    [Fact]
    public void ThresholdText_WithStepSize_IncludesStepCount()
    {
        var editor = MakeEditor(stepSizeDegrees: 30);
        Assert.Contains("step", editor.ClockwiseThresholdText, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HasStepInfo_True_WhenStepSizeKnown()
    {
        var editor = MakeEditor(stepSizeDegrees: 30);
        Assert.True(editor.HasStepInfo);
        Assert.Contains("30", editor.StepInfo);
    }

    [Fact]
    public void Threshold_UserChange_AboveMinimum_Applies()
    {
        var applied = new List<(bool Clockwise, double Deg)>();
        var editor = MakeEditor(stepSizeDegrees: 30, applyThreshold: (_, cw, deg) =>
        {
            applied.Add((cw, deg));
            return Task.CompletedTask;
        });

        editor.ClockwiseThreshold = 60; // a real slider gesture (>= ThresholdMin = 30)

        Assert.Single(applied);
        Assert.Equal((true, 60), applied[0]);
        Assert.Equal(60, editor.ClockwiseThreshold);
    }

    [Fact]
    public void Threshold_SubMinimumWriteback_IsIgnoredAndSnappedBack()
    {
        // A slider rebuilt by WheelBindingsEditor.Refresh can push its raw stored value back through the TwoWay binding
        // before Minimum is applied, landing below ThresholdMin. That must not persist (it would clobber
        // the applied value and loop) — the display snaps back to a valid value instead (#wheel-sensitivity).
        var applied = new List<(bool Clockwise, double Deg)>();
        var editor = MakeEditor(stepSizeDegrees: 30, applyThreshold: (_, cw, deg) =>
        {
            applied.Add((cw, deg));
            return Task.CompletedTask;
        });

        editor.ClockwiseThreshold = 1;         // below ThresholdMin (30) — spurious rebuilt-slider writeback
        editor.CounterClockwiseThreshold = 1;

        Assert.Empty(applied);                 // nothing persisted
        Assert.Equal(30, editor.ClockwiseThreshold);         // snapped back to the minimum
        Assert.Equal(30, editor.CounterClockwiseThreshold);
    }

    [Fact]
    public async Task AppPresets_ApplyPair_AndSwapDirections()
    {
        (AuxBinding Cw, AuxBinding Ccw)? saved = null;
        var cwRow = new ButtonBinding(0, new AuxBinding(AuxKind.Keyboard, new AuxCombo(false, false, false, "RightBracket"), AuxKeyBinding.None, AuxKeyBinding.None),
            false, "", true, null, "Clockwise");
        var ccwRow = new ButtonBinding(0, new AuxBinding(AuxKind.Keyboard, new AuxCombo(false, false, false, "LeftBracket"), AuxKeyBinding.None, AuxKeyBinding.None),
            false, "", true, null, "Counter-clockwise");

        var editor = new WheelEditor(
            wheelIndex: 0,
            title: "Wheel",
            showTitle: false,
            clockwise: cwRow,
            counterClockwise: ccwRow,
            buttons: new List<ButtonBinding>(),
            clockwiseThreshold: 45,
            counterClockwiseThreshold: 45,
            stepSizeDegrees: 45,
            applyThreshold: null,
            applyPair: (_, cw, ccw) =>
            {
                saved = (cw, ccw);
                return Task.CompletedTask;
            },
            initialAppKey: "photoshop");

        Assert.True(editor.AppTabs.Single(t => t.Key == "photoshop").IsSelected);
        Assert.True(editor.AppPairPresets.Single(p => p.Pair.Id == "ps-pair-brush").IsSelected);

        var zoomPair = editor.AppPairPresets.Single(p => p.Pair.Id == "ps-pair-zoom");
        await zoomPair.PickCommand.ExecuteAsync(zoomPair);
        Assert.NotNull(saved);
        Assert.Equal("Equal", saved!.Value.Cw.Combo.Key);
        Assert.True(saved.Value.Cw.Combo.Ctrl);
        Assert.Equal("Minus", saved.Value.Ccw.Combo.Key);

        await editor.SwapDirectionsCommand.ExecuteAsync(null);
        Assert.Equal("LeftBracket", saved.Value.Cw.Combo.Key);
        Assert.Equal("RightBracket", saved.Value.Ccw.Combo.Key);

        // New apps (GIMP, Aseprite) also appear on WheelEditor with valid pairs.
        var aseTab = editor.AppTabs.Single(t => t.Key == "aseprite");
        aseTab.PickCommand.Execute(aseTab);
        Assert.Contains(editor.AppPairPresets, p => p.Pair.Id == "ase-pair-frames");
    }

    [Fact]
    public void MotionTouch_TogglesAndSliders_Apply_And_GuardWritebacks()
    {
        var enabledCalls = new List<bool>();
        var speedCalls = new List<double>();
        var glideCalls = new List<double>();

        var editor = new WheelEditor(
            wheelIndex: 0,
            title: "Wheel",
            showTitle: false,
            clockwise: Row("Slide Down"),
            counterClockwise: Row("Slide Up"),
            buttons: new List<ButtonBinding>(),
            clockwiseThreshold: 45,
            counterClockwiseThreshold: 45,
            stepSizeDegrees: 45,
            applyThreshold: (_, _, _) => Task.CompletedTask,
            motionTouchEnabled: false,
            motionTouchSpeed: 1.5,
            motionTouchGlide: 1.5,
            applyMotionEnabled: (_, v) => { enabledCalls.Add(v); return Task.CompletedTask; },
            applyMotionSpeed: (_, v) => { speedCalls.Add(v); return Task.CompletedTask; },
            applyMotionGlide: (_, v) => { glideCalls.Add(v); return Task.CompletedTask; });

        // Seeding must not fire persistence callbacks.
        Assert.Empty(enabledCalls);
        Assert.Empty(speedCalls);
        Assert.Empty(glideCalls);
        Assert.Equal("1.5×", editor.MotionTouchSpeedText);
        Assert.Contains("s)", editor.MotionTouchGlideText);

        editor.MotionTouchEnabled = true;
        editor.MotionTouchSpeed = 2.5;
        editor.MotionTouchGlide = 2.25;

        Assert.Equal([true], enabledCalls);
        Assert.Equal([2.5], speedCalls);
        Assert.Equal([2.25], glideCalls);
        Assert.Equal("2.5×", editor.MotionTouchSpeedText);

        // Spurious < 0.5 writeback during slider teardown must clamp cleanly without persisting.
        editor.MotionTouchSpeed = 0.0;
        Assert.Single(speedCalls);
        Assert.Equal(WheelEditor.DefaultMotionSpeed, editor.MotionTouchSpeed);

        editor.MotionTouchGlide = 0.0;
        Assert.Equal("Off", editor.MotionTouchGlideText);
    }
}
