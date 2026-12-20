using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using OpenTabletArtist.Helpers;

namespace OpenTabletArtist.Controls;

/// <summary>
/// A live vertical touch-strip / scrollbar gauge: a touch-strip capsule with numbered 1..8 touch zones,
/// a large sliding contact marker with fading motion trail, and prominent up/down direction arrows.
/// Expands cleanly into available vertical space on the Touch Strip page.
/// </summary>
public sealed class WheelGauge : Control
{
    private static readonly IBrush CapsuleFill = new SolidColorBrush(Color.FromArgb(0x16, 0x88, 0x88, 0x98));
    private static readonly IBrush CapsuleStroke = new SolidColorBrush(Color.FromArgb(0x42, 0x88, 0x88, 0x98));
    private static readonly IBrush Track = new SolidColorBrush(Color.FromArgb(0x38, 0x88, 0x88, 0x96));
    private static readonly IBrush Muted = new SolidColorBrush(Color.FromArgb(0x96, 0x88, 0x88, 0x96));
    private static readonly IBrush DotRing = Brushes.White;
    private static Typeface UiFace => AppFonts.UiTypeface();
    private static readonly Color FallbackAccent = Color.FromRgb(0xE0, 0x21, 0x8A);

    public static readonly StyledProperty<double?> PositionProperty =
        AvaloniaProperty.Register<WheelGauge, double?>(nameof(Position));
    public static readonly StyledProperty<bool> TurningClockwiseProperty =
        AvaloniaProperty.Register<WheelGauge, bool>(nameof(TurningClockwise));
    public static readonly StyledProperty<bool> TurningCounterClockwiseProperty =
        AvaloniaProperty.Register<WheelGauge, bool>(nameof(TurningCounterClockwise));
    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<WheelGauge, IBrush?>(nameof(AccentBrush));

    public double? Position { get => GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public bool TurningClockwise { get => GetValue(TurningClockwiseProperty); set => SetValue(TurningClockwiseProperty, value); }
    public bool TurningCounterClockwise { get => GetValue(TurningCounterClockwiseProperty); set => SetValue(TurningCounterClockwiseProperty, value); }
    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }

    private sealed class TrailDot { public double Norm; public double Life; }
    private readonly List<TrailDot> _trail = new();
    private double? _lastNorm;
    private double _speed;
    private DispatcherTimer? _decay;

    private const int MaxTrail = 20;
    private const double DecayPerTick = 0.075;

    static WheelGauge()
    {
        AffectsRender<WheelGauge>(PositionProperty, TurningClockwiseProperty,
            TurningCounterClockwiseProperty, AccentBrushProperty);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 136 : Math.Clamp(availableSize.Width, 108, 180);
        double h = double.IsInfinity(availableSize.Height) ? 320 : Math.Max(220, availableSize.Height);
        return new Size(w, h);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PositionProperty)
            OnPositionChanged(change.GetNewValue<double?>());
    }

    private void OnPositionChanged(double? value)
    {
        if (value is not double norm) { _lastNorm = null; return; }
        norm = Clamp01(norm);
        if (_lastNorm is double prev)
        {
            double d = Math.Abs(norm - prev);
            d = Math.Min(d, 1 - d);
            if (d > 0.0008)
            {
                _trail.Insert(0, new TrailDot { Norm = prev, Life = 1 });
                if (_trail.Count > MaxTrail) _trail.RemoveRange(MaxTrail, _trail.Count - MaxTrail);
                _speed = Math.Min(1.0, _speed + d * 4.0);
                EnsureDecayRunning();
            }
        }
        _lastNorm = norm;
    }

    private void EnsureDecayRunning()
    {
        if (_decay != null) return;
        _decay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _decay.Tick += (_, _) =>
        {
            double decay = DecayPerTick * (1.0 - 0.55 * _speed);
            for (int i = _trail.Count - 1; i >= 0; i--)
            {
                _trail[i].Life -= decay;
                if (_trail[i].Life <= 0) _trail.RemoveAt(i);
            }
            _speed *= 0.85;
            if (_trail.Count == 0) { _speed = 0; _decay?.Stop(); _decay = null; }
            InvalidateVisual();
        };
        _decay.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _decay?.Stop();
        _decay = null;
        _trail.Clear();
        _lastNorm = null;
        _speed = 0;
    }

    public override void Render(DrawingContext ctx)
    {
        var accent = (AccentBrush as ISolidColorBrush)?.Color ?? FallbackAccent;
        var accentBrush = new SolidColorBrush(accent);
        var b = Bounds;
        double lineX = Math.Round(b.Width * 0.42);
        double topY = 30;
        double bottomY = b.Height - 30;
        if (bottomY <= topY) return;

        // Touch-strip hardware capsule framing the vertical slider track.
        double capsuleWidth = 38;
        var capsuleRect = new Rect(lineX - capsuleWidth / 2, topY - 10, capsuleWidth, (bottomY - topY) + 20);
        ctx.DrawRectangle(CapsuleFill, new Pen(CapsuleStroke, 1.2), capsuleRect, capsuleWidth / 2, capsuleWidth / 2);

        // Central track rail.
        var trackPen = new Pen(Track, 5, lineCap: PenLineCap.Round);
        var tickPen = new Pen(Track, 1.5, lineCap: PenLineCap.Round);
        var activeTickPen = new Pen(accentBrush, 2.5, lineCap: PenLineCap.Round);
        ctx.DrawLine(trackPen, new Point(lineX, topY), new Point(lineX, bottomY));

        // Subtle direction fill when actively sliding up or down.
        if (TurningCounterClockwise || TurningClockwise)
        {
            double midY = (topY + bottomY) * 0.5;
            var dirBrush = new SolidColorBrush(Color.FromArgb(0x30, accent.R, accent.G, accent.B));
            var dirPen = new Pen(dirBrush, 7, lineCap: PenLineCap.Round);
            ctx.DrawLine(dirPen, new Point(lineX, midY), new Point(lineX, TurningCounterClockwise ? topY : bottomY));
        }

        // 1..8 numbered zones / segments along the touch strip.
        int? activeStep = Position is double activeNorm
            ? Math.Clamp((int)Math.Floor(Clamp01(activeNorm) * 8.0) + 1, 1, 8)
            : null;

        for (int i = 0; i < 8; i++)
        {
            int labelNum = i + 1;
            double y = topY + (i / 7.0) * (bottomY - topY);
            bool isStepActive = activeStep == labelNum;
            ctx.DrawLine(isStepActive ? activeTickPen : tickPen,
                new Point(lineX - 9, y), new Point(lineX + 9, y));
            DrawCentered(ctx, new Point(lineX + 32, y), labelNum.ToString(CultureInfo.InvariantCulture),
                isStepActive ? 13 : 11.5, isStepActive ? accentBrush : Muted);
        }

        // Top / bottom slide indicators (highlight in accent when sliding that direction).
        DrawCentered(ctx, new Point(lineX, 12), "↑", 16, TurningCounterClockwise ? accentBrush : Muted);
        DrawCentered(ctx, new Point(lineX, b.Height - 12), "↓", 16, TurningClockwise ? accentBrush : Muted);

        // Fading motion trail along the vertical line.
        foreach (var dot in _trail)
        {
            double y = PointY(topY, bottomY, dot.Norm);
            byte a = (byte)(dot.Life * (0x65 + 0x75 * _speed));
            var brush = new SolidColorBrush(Color.FromArgb(a, accent.R, accent.G, accent.B));
            double r = (3 + 4 * dot.Life) * (1 + 0.35 * _speed);
            ctx.DrawEllipse(brush, null, new Point(lineX, y), r, r);
        }

        // Active marker dot on the vertical track.
        if (Position is double norm)
        {
            double y = PointY(topY, bottomY, norm);
            var marker = new Point(lineX, y);
            if (_speed > 0.02)
            {
                byte g = (byte)(0x60 * _speed);
                double gr = 12 + 12 * _speed;
                ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(g, accent.R, accent.G, accent.B)), null, marker, gr, gr);
            }
            ctx.DrawEllipse(accentBrush, new Pen(DotRing, 2.5), marker, 9, 9);
        }
        else if (TurningClockwise || TurningCounterClockwise)
        {
            double y = TurningClockwise ? bottomY - 14 : topY + 14;
            ctx.DrawEllipse(accentBrush, new Pen(DotRing, 2.5), new Point(lineX, y), 8.5, 8.5);
        }
    }

    private static double PointY(double topY, double bottomY, double norm) =>
        topY + Clamp01(norm) * (bottomY - topY);

    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    private static void DrawCentered(DrawingContext ctx, Point center, string text, double size, IBrush brush)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, UiFace, size, brush);
        ctx.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2));
    }
}
