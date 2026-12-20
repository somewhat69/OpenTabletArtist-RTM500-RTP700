using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Helpers;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;

namespace OpenTabletArtist.Views;

public partial class TestView : UserControl
{
    private TestViewModel? _vm;
    private (double X, double Y)? _pointerNorm;

    public TestView()
    {
        InitializeComponent();
        // Keep raw driver dynamics active and suppress direct OS-pointer ink; in Relative mode we
        // pair the live pointer coordinates below with the daemon's processed pressure and tilt.
        PaintCanvas.IgnorePointer = true;
        PaintCanvas.AddHandler(InputElement.PointerEnteredEvent, OnCanvasPointer, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
        PaintCanvas.AddHandler(InputElement.PointerMovedEvent, OnCanvasPointer, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
        PaintCanvas.AddHandler(InputElement.PointerPressedEvent, OnCanvasPointer, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
        PaintCanvas.AddHandler(InputElement.PointerReleasedEvent, OnCanvasPointer, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
        PaintCanvas.AddHandler(InputElement.PointerExitedEvent, OnCanvasPointerExited, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm != null)
        {
            _vm.DriverSample -= OnDriverSample;
            _vm.ClearRequested -= OnClearRequested;
            _vm.PropertyChanged -= OnModelPropertyChanged;
        }
        _pointerNorm = null;
        _vm = DataContext as TestViewModel;
        if (_vm != null)
        {
            _vm.DriverSample += OnDriverSample;
            _vm.ClearRequested += OnClearRequested;
            _vm.PropertyChanged += OnModelPropertyChanged;
        }
    }

    private void OnCanvasPointer(object? sender, PointerEventArgs e)
    {
        var bounds = PaintCanvas.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            _pointerNorm = null;
            return;
        }

        var pos = e.GetPosition(PaintCanvas);
        SetPointerNormalized(pos.X / bounds.Width, pos.Y / bounds.Height);
    }

    internal void SetPointerNormalized(double nx, double ny)
    {
        if (nx is < 0 or > 1 || ny is < 0 or > 1)
        {
            _pointerNorm = null;
            if (_vm?.UsesPointerPosition == true)
                PaintCanvas.EndStroke();
            return;
        }

        _pointerNorm = (nx, ny);
    }

    private void OnCanvasPointerExited(object? sender, PointerEventArgs e)
    {
        _pointerNorm = null;
        if (_vm?.UsesPointerPosition == true)
            PaintCanvas.EndStroke();
    }

    // Driver stream: update readouts; in Absolute mode map raw tablet position to the canvas, and in
    // Relative mode use the live OS cursor position paired with the driver's processed pressure/tilt.
    private void OnDriverSample(PenSample s, double pressure)
    {
        if (_vm is null) return;
        _vm.UpdateReadout(s);
        if (!_vm.DriverPositioned && !_vm.UsesPointerPosition) // disabled state: readouts only
        {
            _vm.NoteOutcome(TestViewModel.SampleOutcome.OffCanvas);
            return;
        }

        if (!TryResolveCanvasPosition(s, out var nx, out var ny))
        {
            PaintCanvas.EndStroke(); // pen points outside the canvas region — break the stroke
            ShowAnnotations(s, at: null);
            _vm.NoteOutcome(TestViewModel.SampleOutcome.OffCanvas);
            return;
        }

        // The canvas draws the processed pressure, like the Pen page's processed canvas; the readouts above
        // keep showing what the tablet reported. Pressure 0 is not a stroke, so no ink.
        var inked = PaintCanvas.AddSample(s with { X = nx, Y = ny, Pressure = pressure, IsDown = pressure > 0 });
        _vm.NoteOutcome(inked ? TestViewModel.SampleOutcome.Drawn : TestViewModel.SampleOutcome.Hover);
        _vm.UpdateCanvasPosition(nx * PaintCanvas.Bounds.Width, ny * PaintCanvas.Bounds.Height);

        ShowAnnotations(s, new Point(nx * PaintCanvas.Bounds.Width, ny * PaintCanvas.Bounds.Height));
    }

    /// <summary>
    /// Puts the current brush's annotation on the overlay, at <paramref name="at"/> (canvas position; the overlay
    /// lies exactly over the canvas), or clears it when the pen is off the canvas (null). Shown hovering as well as
    /// drawing: the crosshair brush's crosshair, and the Tilt Azimuth, Full Tilt and Barrel Rotation brushes'
    /// orientation ellipse, so the pen's lean or turn is visible before it touches.
    /// </summary>
    internal void ShowAnnotations(PenSample s, Point? at)
    {
        if (at is not { } p || _vm is null)
        {
            Overlay.HideAll();
            return;
        }

        if (_vm.BrushMode == PenBrushMode.PointerOnly) Overlay.ShowCrosshair(p);
        else Overlay.HideCrosshair();

        if (_vm.BrushMode == PenBrushMode.AzimuthToRotation)
            Overlay.ShowOrientation(Controls.PenOverlay.AzimuthMarkFor(p, s.TiltX, s.TiltY));
        else if (_vm.BrushMode == PenBrushMode.AltitudeToSize)
            Overlay.ShowOrientation(Controls.PenOverlay.FullTiltMarkFor(p, s.TiltX, s.TiltY));
        else if (_vm.BrushMode == PenBrushMode.TwistToRotation)
            Overlay.ShowOrientation(Controls.PenOverlay.TwistMarkFor(p, s.Twist, s.HasTwist));
        else Overlay.HideOrientation();
    }

    // Changing brush takes the old brush's annotation away at once, not at the pen's next report.
    private void OnModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TestViewModel.BrushMode)) Overlay.HideAll();
    }

    private bool TryResolveCanvasPosition(PenSample s, out double nx, out double ny)
    {
        nx = ny = 0;
        if (_vm is null) return false;

        if (_vm.DriverPositioned)
        {
            return _vm.MapRawToDesktop(s.RawX, s.RawY) is { } desktop
                && PenSampleMapping.TryDesktopToCanvasNormalized(PaintCanvas, desktop, out nx, out ny)
                && nx is >= 0 and <= 1 && ny is >= 0 and <= 1;
        }

        if (_vm.UsesPointerPosition && _pointerNorm is { } pointer)
        {
            nx = pointer.X;
            ny = pointer.Y;
            return nx is >= 0 and <= 1 && ny is >= 0 and <= 1;
        }

        return false;
    }

    // Typed nav creates a fresh TestView each visit; detach from the long-lived VM on unload so
    // discarded views don't keep handling driver samples / clears (Codex #94).
    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        _pointerNorm = null;
        if (_vm != null)
        {
            _vm.DriverSample -= OnDriverSample;
            _vm.ClearRequested -= OnClearRequested;
            _vm.PropertyChanged -= OnModelPropertyChanged;
        }
    }

    private void OnClearRequested() => PaintCanvas.Clear();

    // Copy the current drawing to the clipboard as an image (Windows CF_DIB), so it can be pasted into
    // another app. A snapshot/clipboard failure surfaces a toast instead of silently doing nothing (#609).
    private void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (PaintCanvas.Snapshot() is not { } snap) return;
        if (!ClipboardImage.CopyBgra(snap.Bgra, snap.Width, snap.Height))
            ProfileToast.Show(ClipboardImage.FailureHint, "IconAlert");
    }

    private static readonly FilePickerFileType PngFileType = new("PNG image") { Patterns = ["*.png"], MimeTypes = ["image/png"] };

    // Save the drawing as a PNG. The picker needs the window's StorageProvider, so it lives here, like Copy.
    private async void OnExportPng(object? sender, RoutedEventArgs e)
    {
        if (PaintCanvas.Snapshot() is not { } snap) return;
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        if (PngImage.Encode(snap.Bgra, snap.Width, snap.Height) is not { } png)
        { ProfileToast.Show("Couldn't turn the drawing into a PNG.", "IconAlert"); return; }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export drawing as PNG",
            SuggestedFileName = PngImage.SuggestedFileName(DateTime.Now),
            DefaultExtension = "png",
            FileTypeChoices = [PngFileType],
        });
        if (file is null) return; // cancelled

        try
        {
            await using var stream = await file.OpenWriteAsync();
            await stream.WriteAsync(png);
            ProfileToast.Show($"Saved {file.Name}", "IconCheckCircle");
        }
        catch (Exception ex)
        {
            ProfileToast.Show($"Couldn't save the drawing: {ex.Message}", "IconAlert");
        }
    }
}
