using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTabletArtist.Domain;
using OpenTabletDriver.Desktop.Profiles;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// Editor state for a single tablet wheel: a clockwise + counter-clockwise rotation binding (each a
/// <see cref="ButtonBinding"/>), any wheel buttons, per-direction activation thresholds (how far you
/// turn before the action fires), optional motion-based touch tuning, and step-size info. Live rotation
/// reports flash the matching row by toggling its <see cref="ButtonBinding.IsPressed"/> — reusing the
/// ExpressKeys press highlight.
/// </summary>
public partial class WheelEditor : ObservableObject
{
    public const double MinMotionSpeed = WheelBindingSettings.MinMotionTouchSpeed;
    public const double MaxMotionSpeed = WheelBindingSettings.MaxMotionTouchSpeed;
    public const double DefaultMotionSpeed = WheelBindingSettings.DefaultMotionTouchSpeed;
    public const double MinMotionGlide = WheelBindingSettings.MinMotionTouchGlide;
    public const double MaxMotionGlide = WheelBindingSettings.MaxMotionTouchGlide;
    public const double DefaultMotionGlide = WheelBindingSettings.DefaultMotionTouchGlide;

    private readonly Func<int, bool, double, Task>? _applyThreshold;
    private readonly Func<int, AuxBinding, AuxBinding, Task>? _applyPair;
    private readonly Action<int, string>? _onAppSelected;
    private readonly Func<int, bool, Task>? _applyMotionEnabled;
    private readonly Func<int, double, Task>? _applyMotionSpeed;
    private readonly Func<int, double, Task>? _applyMotionGlide;
    private readonly double _wheelSteps;   // StepCount (360 / step°); 0 when unknown
    private int? _lastPosition;
    private double _relAccum;               // running synthetic position for relative wheels (in steps)
    private CancellationTokenSource? _flashCts;
    private bool _suppress;

    public int WheelIndex { get; }
    public string Title { get; }
    public bool ShowTitle { get; }

    public ButtonBinding Clockwise { get; }
    public ButtonBinding CounterClockwise { get; }
    public IReadOnlyList<ButtonBinding> Buttons { get; }
    public bool HasButtons => Buttons.Count > 0;

    /// <summary>False while wheel mapping is suspended / read-only — dims the sensitivity sliders.</summary>
    public bool CanEdit => _applyThreshold != null;

    public bool HasStepInfo { get; }
    public string StepInfo { get; } = "";
    public double StepCount => _wheelSteps;

    // Sensitivity slider bounds (degrees). Snaps to whole steps when the step size is known.
    public double ThresholdMin { get; }
    public double ThresholdMax { get; }
    public double ThresholdTick { get; }

    [ObservableProperty] private double _clockwiseThreshold;
    [ObservableProperty] private double _counterClockwiseThreshold;
    public string ClockwiseThresholdText => ThresholdText(ClockwiseThreshold);
    public string CounterClockwiseThresholdText => ThresholdText(CounterClockwiseThreshold);

    [ObservableProperty] private bool _motionTouchEnabled;
    [ObservableProperty] private double _motionTouchSpeed = DefaultMotionSpeed;
    [ObservableProperty] private double _motionTouchGlide = DefaultMotionGlide;
    public string MotionTouchSpeedText =>
        string.Create(CultureInfo.InvariantCulture, $"{MotionTouchSpeed:0.##}×");
    public string MotionTouchGlideText => MotionTouchGlide <= 0.01
        ? "Off"
        : string.Create(CultureInfo.InvariantCulture,
            $"{MotionTouchGlide:0.##}× ({EstimatedGlideSeconds(MotionTouchGlide):0.0}s)");

    // Live gauge state: LivePosition is 0..1 around the ring (null before the first touch / relative
    // wheels); the turning flags drive the direction glyph and fade with the row flash.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveZoneLabel))]
    [NotifyPropertyChangedFor(nameof(LiveDirectionLabel))]
    private double? _livePosition;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveDirectionLabel))]
    private bool _turningClockwise;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveDirectionLabel))]
    private bool _turningCounterClockwise;

    public string LiveZoneLabel => LivePosition is double norm
        ? $"Zone {Math.Clamp((int)Math.Floor(Math.Clamp(norm, 0, 1) * (StepCount > 1 ? StepCount : 8.0)) + 1, 1, (int)(StepCount > 1 ? StepCount : 8))} / {(int)(StepCount > 1 ? StepCount : 8)}"
        : "Idle";

    public string LiveDirectionLabel =>
        TurningCounterClockwise ? "Sliding up ↑"
        : TurningClockwise ? "Sliding down ↓"
        : LivePosition is not null ? "Touching strip"
        : "Slide strip to test";

    public string MotionSummary => MotionTouchEnabled
        ? $"Motion touch · Speed {MotionTouchSpeedText} · Glide {MotionTouchGlideText}"
        : "Standard stepped mode";

    public WheelEditor(int wheelIndex, string title, bool showTitle,
        ButtonBinding clockwise, ButtonBinding counterClockwise, IReadOnlyList<ButtonBinding> buttons,
        double clockwiseThreshold, double counterClockwiseThreshold, double? stepSizeDegrees,
        Func<int, bool, double, Task>? applyThreshold,
        Func<int, AuxBinding, AuxBinding, Task>? applyPair = null,
        string? initialAppKey = null,
        Action<int, string>? onAppSelected = null,
        bool motionTouchEnabled = false,
        double motionTouchSpeed = DefaultMotionSpeed,
        double motionTouchGlide = DefaultMotionGlide,
        Func<int, bool, Task>? applyMotionEnabled = null,
        Func<int, double, Task>? applyMotionSpeed = null,
        Func<int, double, Task>? applyMotionGlide = null)
    {
        WheelIndex = wheelIndex;
        Title = title;
        ShowTitle = showTitle;
        Clockwise = clockwise;
        CounterClockwise = counterClockwise;
        Buttons = buttons;
        _applyThreshold = applyThreshold;
        _applyPair = applyPair;
        _onAppSelected = onAppSelected;
        _applyMotionEnabled = applyMotionEnabled;
        _applyMotionSpeed = applyMotionSpeed;
        _applyMotionGlide = applyMotionGlide;

        AppTabs = AppScrollPresets.Apps
            .Select(a => new WheelAppTabOption(a.Key, a.Name, SelectAppCommand))
            .ToList();
        var chosenKey = initialAppKey
            ?? AppScrollPresets.DetectAppKey(clockwise.Applied, counterClockwise.Applied)
            ?? AppScrollPresets.Apps[0].Key;
        SelectAppKey(chosenKey, notifyHost: false);

        if (stepSizeDegrees is > 0 and double step)
        {
            HasStepInfo = true;
            _wheelSteps = Math.Round(360.0 / step);
            StepInfo = $"≈{step:0.#}° per step · {_wheelSteps:0} steps per full turn";
            ThresholdMin = step;
            ThresholdMax = Math.Max(step * 4, 180);
            ThresholdTick = step;
        }
        else
        {
            ThresholdMin = 1;
            ThresholdMax = 180;
            ThresholdTick = 1;
        }

        _suppress = true;   // seed from the profile without scheduling a save
        ClockwiseThreshold = Clamp(clockwiseThreshold);
        CounterClockwiseThreshold = Clamp(counterClockwiseThreshold);
        MotionTouchEnabled = motionTouchEnabled;
        MotionTouchSpeed = ClampSpeed(motionTouchSpeed);
        MotionTouchGlide = ClampGlide(motionTouchGlide);
        _suppress = false;
    }

    private double Clamp(double v) => v < ThresholdMin ? ThresholdMin : v > ThresholdMax ? ThresholdMax : v;

    private static double ClampSpeed(double v) =>
        !double.IsFinite(v) || v <= 0 ? DefaultMotionSpeed : Math.Clamp(v, 0.5, 4.0);

    private static double ClampGlide(double v) =>
        !double.IsFinite(v) || v < 0 ? DefaultMotionGlide : Math.Clamp(v, 0.0, 3.0);

    private static double EstimatedGlideSeconds(double glide) =>
        3.56 * (0.10 + 0.26 * Math.Clamp(glide, 0.0, 3.0));

    private string ThresholdText(double deg)
    {
        if (!HasStepInfo) return $"{deg:0}°";
        double steps = Math.Max(1, Math.Round(deg / ThresholdTick));
        return $"{deg:0}° · every {steps:0} {(steps == 1 ? "step" : "steps")}";
    }

    partial void OnClockwiseThresholdChanged(double value)
    {
        OnPropertyChanged(nameof(ClockwiseThresholdText));
        if (_suppress || IsSpuriousWriteback(value)) return;
        _ = _applyThreshold?.Invoke(WheelIndex, true, value);
    }

    partial void OnCounterClockwiseThresholdChanged(double value)
    {
        OnPropertyChanged(nameof(CounterClockwiseThresholdText));
        if (_suppress || IsSpuriousWriteback(value)) return;
        _ = _applyThreshold?.Invoke(WheelIndex, false, value);
    }

    partial void OnMotionTouchEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(MotionSummary));
        if (_suppress) return;
        _ = _applyMotionEnabled?.Invoke(WheelIndex, value);
    }

    partial void OnMotionTouchSpeedChanged(double value)
    {
        OnPropertyChanged(nameof(MotionTouchSpeedText));
        OnPropertyChanged(nameof(MotionSummary));
        if (_suppress) return;
        if (value < 0.5)
        {
            _suppress = true;
            MotionTouchSpeed = ClampSpeed(value);
            _suppress = false;
            return;
        }
        _ = _applyMotionSpeed?.Invoke(WheelIndex, ClampSpeed(value));
    }

    partial void OnMotionTouchGlideChanged(double value)
    {
        OnPropertyChanged(nameof(MotionTouchGlideText));
        OnPropertyChanged(nameof(MotionSummary));
        if (_suppress) return;
        _ = _applyMotionGlide?.Invoke(WheelIndex, ClampGlide(value));
    }

    /// <summary>
    /// A slider rebuilt by RefreshWheels (which runs after every apply) can push its raw stored value back
    /// through the TwoWay binding before its Minimum is applied. For wheels whose stored threshold sits
    /// below one full step, that lands below <see cref="ThresholdMin"/> — which the slider clamps user
    /// input to, so it's never a real gesture. Persisting it would clobber the just-applied value and, via
    /// the rebuild it triggers, loop forever (the sensitivity slider "snapping back"). Snap the display
    /// back to a valid value and don't apply it.
    /// </summary>
    private bool IsSpuriousWriteback(double value)
    {
        if (value >= ThresholdMin) return false;
        _suppress = true;
        ClockwiseThreshold = Clamp(ClockwiseThreshold);
        CounterClockwiseThreshold = Clamp(CounterClockwiseThreshold);
        _suppress = false;
        return true;
    }

    // ── Live rotation feedback ──────────────────────────────────────────────
    /// <summary>Absolute-wheel (touch-ring) position update. Computes a wrapped delta the same way the
    /// daemon does (see OTD WheelBindings.ComputeAbsoluteWheelDelta) so the flash matches the binding
    /// that actually fires; null resets tracking (finger lifted).</summary>
    public void OnAbsolutePosition(uint? position)
    {
        if (position is not uint pos) { _lastPosition = null; return; }  // idle / no change → keep last marker
        if (_wheelSteps > 0) LivePosition = pos / _wheelSteps;
        if (_lastPosition is int last && _wheelSteps > 0)
        {
            // OTD's delta sign is positive for its "clockwise", but the reported position runs opposite
            // to physical rotation on tested rings — so a negative delta is a physical clockwise turn.
            // Kept in step with the inverted CW/CCW store mapping in TabletDetailViewModel.RefreshWheels.
            double d = ((pos - (double)last + 1.5 * _wheelSteps) % _wheelSteps) - 0.5 * _wheelSteps;
            if (d < 0) Flash(clockwise: true);
            else if (d > 0) Flash(clockwise: false);
        }
        _lastPosition = (int)pos;
    }

    /// <summary>Relative-wheel step delta (signed steps since the last report). Inverted to match the
    /// physical CW/CCW mapping used for the binding stores (see TabletDetailViewModel.RefreshWheels).</summary>
    public void OnRelativeDelta(int delta)
    {
        if (delta == 0) return;
        Flash(clockwise: delta < 0);

        // Relative wheels report no absolute position, so accumulate the signed steps into a synthetic
        // ring position — that drives the same moving marker + fading trail an absolute ring gets, so a
        // relative wheel (e.g. the Wacom PTK-670, 24 steps/turn) animates instead of only flashing a
        // direction (#308). Subtract the delta so the marker turns the same physical way you turn the
        // wheel (OTD's delta sign runs opposite to physical rotation on tested relative wheels).
        if (_wheelSteps > 0)
        {
            _relAccum -= delta;
            double m = _relAccum % _wheelSteps;
            if (m < 0) m += _wheelSteps;
            LivePosition = m / _wheelSteps;
        }
    }

    /// <summary>Clears live gauge/flash state when leaving the Wheel tab or stopping the stream.</summary>
    public void ClearLiveState()
    {
        _flashCts?.Cancel();
        _lastPosition = null;
        _relAccum = 0;
        LivePosition = null;
        Clockwise.IsPressed = false;
        CounterClockwise.IsPressed = false;
        TurningClockwise = false;
        TurningCounterClockwise = false;
        foreach (var b in Buttons) b.IsPressed = false;
    }

    private void Flash(bool clockwise)
    {
        Clockwise.IsPressed = clockwise;
        CounterClockwise.IsPressed = !clockwise;
        TurningClockwise = clockwise;
        TurningCounterClockwise = !clockwise;
        _flashCts?.Cancel();
        var cts = _flashCts = new CancellationTokenSource();
        _ = ResetAsync(cts.Token);

        async Task ResetAsync(CancellationToken ct)
        {
            try { await Task.Delay(220, ct); }
            catch (TaskCanceledException) { return; }
            if (ct.IsCancellationRequested) return;
            Clockwise.IsPressed = false;
            CounterClockwise.IsPressed = false;
            TurningClockwise = false;
            TurningCounterClockwise = false;
        }
    }

    // ── Huion-style per-app pair presets ────────────────────────────────────────

    public IReadOnlyList<WheelAppTabOption> AppTabs { get; }
    [ObservableProperty] private IReadOnlyList<WheelPairPresetOption> _appPairPresets = Array.Empty<WheelPairPresetOption>();

    private string _selectedAppKey = "";

    [RelayCommand]
    private void SelectApp(WheelAppTabOption? tab)
    {
        if (tab == null) return;
        SelectAppKey(tab.Key, notifyHost: true);
    }

    private void SelectAppKey(string key, bool notifyHost)
    {
        var profile = AppScrollPresets.FindApp(key) ?? AppScrollPresets.Apps[0];
        _selectedAppKey = profile.Key;
        if (notifyHost) _onAppSelected?.Invoke(WheelIndex, _selectedAppKey);

        foreach (var tab in AppTabs)
            tab.IsSelected = string.Equals(tab.Key, _selectedAppKey, StringComparison.OrdinalIgnoreCase);

        var cw = Clockwise.Applied;
        var ccw = CounterClockwise.Applied;
        AppPairPresets = profile.WheelPairs
            .Select(p =>
            {
                bool active = !Clockwise.IsOtherBinding && !CounterClockwise.IsOtherBinding &&
                              ((AppScrollPresets.Matches(cw, p.Clockwise) && AppScrollPresets.Matches(ccw, p.CounterClockwise))
                               || (AppScrollPresets.Matches(cw, p.CounterClockwise) && AppScrollPresets.Matches(ccw, p.Clockwise)));
                return new WheelPairPresetOption(p, ApplyPairPresetCommand) { IsSelected = active };
            })
            .ToList();
    }

    [RelayCommand]
    private async Task ApplyPairPreset(WheelPairPresetOption? option)
    {
        if (option == null || _applyPair == null) return;
        _onAppSelected?.Invoke(WheelIndex, _selectedAppKey);
        await _applyPair(WheelIndex, option.Pair.Clockwise, option.Pair.CounterClockwise);
    }

    [RelayCommand]
    private async Task SwapDirections()
    {
        if (_applyPair == null) return;
        await _applyPair(WheelIndex, CounterClockwise.Applied, Clockwise.Applied);
    }
}

public sealed partial class WheelAppTabOption : ObservableObject
{
    public string Key { get; }
    public string Name { get; }
    public IRelayCommand<WheelAppTabOption?> PickCommand { get; }

    [ObservableProperty] private bool _isSelected;

    public WheelAppTabOption(string key, string name, IRelayCommand<WheelAppTabOption?> pickCommand)
    {
        Key = key;
        Name = name;
        PickCommand = pickCommand;
    }
}

public sealed partial class WheelPairPresetOption : ObservableObject
{
    public ScrollAppPairPreset Pair { get; }
    public string Title => Pair.Title;
    public string Summary => Pair.Summary;
    public string Description => Pair.Description;
    public IAsyncRelayCommand<WheelPairPresetOption?> PickCommand { get; }

    [ObservableProperty] private bool _isSelected;

    public WheelPairPresetOption(ScrollAppPairPreset pair, IAsyncRelayCommand<WheelPairPresetOption?> pickCommand)
    {
        Pair = pair;
        PickCommand = pickCommand;
    }
}
