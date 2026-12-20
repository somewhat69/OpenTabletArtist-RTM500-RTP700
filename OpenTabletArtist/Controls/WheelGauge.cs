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
/// A live vertical touch-strip / scrollbar gauge: a slim framed strip track with 1..8 numbered zones,
/// a crisp contact dot aligned dead-center to the active zone tick, a horizontal accent pointer into a
/// highlighted active number pill badge, fading motion trail, and top/bottom slide arrows.
/// </summary>
public sealed class WheelGauge : Control
{
    private static readonly IBrush CapsuleFill = new SolidColorBrush(Color.FromArgb(0x14, 0x88, 0x88, 0x98));
    private static readonly IBrush CapsuleStroke = new SolidColorBrush(Color.FromArgb(0x38, 0x88, 0x88, 0x98));
    private static readonly IBrush Track = new SolidColorBrush(Color.FromArgb(0x36, 0x88, 0x88, 0x96));
    private static readonly IBrush Muted = new SolidColorBrush(Color.FromArgb(0x96, 0x88, 0x88, 0x96));
    private static readonly IBrush DotRing = Brushes.White;
    private static Typeface UiFace => AppFonts.UiTypeface();
    private static readonly Color FallbackAccent = Color.FromRgb(0xE0, 0x21, 0x8A);

    public static readonly StyledProperty<double?> PositionProperty =
        AvaloniaProperty.Register<WheelGauge, double?>(nameof(Position));
    public static readonly StyledProperty<double> StepCountProperty =
        AvaloniaProperty.Register<WheelGauge, double>(nameof(StepCount), defaultValue: 8);
    public static readonly StyledProperty<bool> TurningClockwiseProperty =
        AvaloniaProperty.Register<WheelGauge, bool>(nameof(TurningClockwise));
    public static readonly StyledProperty<bool> TurningCounterClockwiseProperty =
        AvaloniaProperty.Register<WheelGauge, bool>(nameof(TurningCounterClockwise));
    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<WheelGauge, IBrush?>(nameof(AccentBrush));

    public double? Position { get => GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public double StepCount { get => GetValue(StepCountProperty); set => SetValue(StepCountProperty, value); }
    public bool TurningClockwise { get => GetValue(TurningClockwiseProperty); set => SetValue(TurningClockwiseProperty, value); }
    public bool TurningCounterClockwise { get => GetValue(TurningCounterClockwiseProperty); set => SetValue(TurningCounterClockwiseProperty, value); }
    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }

    private sealed class TrailDot { public double Norm; public double Life; }
    private readonly List<TrailDot> _trail = new();
    private double? _lastNorm;
    private double _speed;
    private DispatcherTimer? _decay;

    private const int MaxTrail = 18;
    private const double DecayPerTick = 0.08;

    static WheelGauge()
    {
        AffectsRender<WheelGauge>(PositionProperty, StepCountProperty, TurningClockwiseProperty,
            TurningCounterClockwiseProperty, AccentBrushProperty);
    }

    /// <summary>
    /// Maps normalized 0..1 step index (<c>pos / stepCount</c>, so an 8-step strip sends 0..7/8)
    /// onto exact endpoint-to-endpoint track space 0..1 so step 0 hits top tick 1 and step N-1 hits bottom tick N.
    /// </summary>
    public static double MapToTrack(double norm, double stepCount)
    {
        double clamped = Clamp01(norm);
        if (stepCount <= 1) return clamped;
        return Math.Clamp(clamped * stepCount / (stepCount - 1.0), 0.0, 1.0);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 116 : Math.Clamp(availableSize.Width, 96, 140);
        double h = double.IsInfinity(availableSize.Height) ? 280 : Math.Max(200, availableSize.Height);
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
        double lineX = 26;
        double badgeX = lineX + 32;
        double topY = 38;
        double bottomY = b.Height - 38;
        if (bottomY <= topY) return;

        double steps = StepCount > 1 ? StepCount : 8;

        // Slim hardware touch-strip capsule framing the central rail (roundish rectangle, 6px corner radius).
        double capsuleWidth = 24;
        var capsuleRect = new Rect(lineX - capsuleWidth / 2, topY - 8, capsuleWidth, (bottomY - topY) + 16);
        ctx.DrawRectangle(CapsuleFill, new Pen(CapsuleStroke, 1), capsuleRect, 6, 6);

        // Slim central track rail.
        var trackPen = new Pen(Track, 2.5, lineCap: PenLineCap.Round);
        var tickPen = new Pen(Track, 1.2, lineCap: PenLineCap.Round);
        var activeTickPen = new Pen(accentBrush, 1.8, lineCap: PenLineCap.Round);
        ctx.DrawLine(trackPen, new Point(lineX, topY), new Point(lineX, bottomY));

        // Subtle direction glow along the active half when swiping up or down.
        if (TurningCounterClockwise || TurningClockwise)
        {
            double midY = (topY + bottomY) * 0.5;
            var dirBrush = new SolidColorBrush(Color.FromArgb(0x2E, accent.R, accent.G, accent.B));
            var dirPen = new Pen(dirBrush, 4.5, lineCap: PenLineCap.Round);
            ctx.DrawLine(dirPen, new Point(lineX, midY), new Point(lineX, TurningCounterClockwise ? topY : bottomY));
        }

        // 1..8 touch strip ticks & numbers (mapped across 0..7/7 endpoints), compact step styling.
        int? activeStep = Position is double activeNorm
            ? Math.Clamp((int)Math.Floor(Clamp01(activeNorm) * 8.0) + 1, 1, 8)
            : null;

        for (int i = 0; i < 8; i++)
        {
            int labelNum = i + 1;
            double y = PointY(topY, bottomY, i / 7.0);
            bool isStepActive = activeStep == labelNum;

            if (isStepActive)
            {
                // Connector line linking the track dot to the compact highlighted zone badge.
                ctx.DrawLine(activeTickPen, new Point(lineX + 5, y), new Point(badgeX - 13, y));
                var pill = new Rect(badgeX - 11, y - 8, 22, 16);
                ctx.DrawRectangle(accentBrush, null, pill, 8, 8);
                DrawCentered(ctx, new Point(badgeX, y), labelNum.ToString(CultureInfo.InvariantCulture),
                    10.5, Brushes.White, FontWeight.Bold);
            }
            else
            {
                ctx.DrawLine(tickPen, new Point(lineX - 3.5, y), new Point(lineX + 3.5, y));
                DrawCentered(ctx, new Point(badgeX, y), labelNum.ToString(CultureInfo.InvariantCulture),
                    10, Muted, FontWeight.Normal);
            }
        }

        // Top / bottom slide indicators with clear spacing outside the capsule border.
        DrawCentered(ctx, new Point(lineX, 12), "↑", 13, TurningCounterClockwise ? accentBrush : Muted, FontWeight.SemiBold);
        DrawCentered(ctx, new Point(lineX, b.Height - 12), "↓", 13, TurningClockwise ? accentBrush : Muted, FontWeight.SemiBold);

        // Fading motion trail along the track.
        foreach (var dot in _trail)
        {
            double y = PointY(topY, bottomY, MapToTrack(dot.Norm, steps));
            byte a = (byte)(dot.Life * (0x55 + 0x65 * _speed));
            var brush = new SolidColorBrush(Color.FromArgb(a, accent.R, accent.G, accent.B));
            double r = (1.8 + 2.2 * dot.Life) * (1 + 0.3 * _speed);
            ctx.DrawEllipse(brush, null, new Point(lineX, y), r, r);
        }

        // Crisp, smaller active finger dot dead-center on the active tick.
        if (Position is double norm)
        {
            double y = PointY(topY, bottomY, MapToTrack(norm, steps));
            var marker = new Point(lineX, y);
            if (_speed > 0.02)
            {
                byte g = (byte)(0x50 * _speed);
                double gr = 8 + 7 * _speed;
                ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(g, accent.R, accent.G, accent.B)), null, marker, gr, gr);
            }
            ctx.DrawEllipse(accentBrush, new Pen(DotRing, 1.6), marker, 4.5, 4.5);
        }
        else if (TurningClockwise || TurningCounterClockwise)
        {
            double y = TurningClockwise ? bottomY - 12 : topY + 12;
            ctx.DrawEllipse(accentBrush, new Pen(DotRing, 1.6), new Point(lineX, y), 4.5, 4.5);
        }
    }

    private static double PointY(double topY, double bottomY, double trackNorm) =>
        topY + Clamp01(trackNorm) * (bottomY - topY);

    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    private static void DrawCentered(DrawingContext ctx, Point center, string text, double size, IBrush brush,
        FontWeight weight = FontWeight.Normal)
    {
        var typeface = new Typeface(UiFace.FontFamily, FontStyle.Normal, weight);
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, brush);
        ctx.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2));
    }
}
