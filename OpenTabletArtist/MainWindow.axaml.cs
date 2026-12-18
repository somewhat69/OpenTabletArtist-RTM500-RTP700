using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Helpers;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OtdInterop;

namespace OpenTabletArtist;

public partial class MainWindow : Window
{
    private bool _allowClose;
    // One-time "still running in the tray" hint, persisted so it only shows on the first close (#72).
    // Skipped for --background sign-in launches (#381).
    private bool _trayHintShown = Program.LaunchInBackground || AppSettings.Get("TrayHintShown") == "true";

    public MainWindow() : this(new MainViewModel()) { }

    public MainWindow(MainViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        // Title stays the bare app name so the taskbar / Alt-Tab entry reads "OpenTabletArtist" (it also
        // shows small in the extended-chrome caption top-left); the version lives on Home's About card.
        Title = "OpenTabletArtist";
        // Regaining focus re-pulls settings so an external edit (e.g. the mapping changed in the OTD UX
        // while we were in the background) is picked up promptly rather than on the next fallback poll.
        Activated += (_, _) => (DataContext as MainViewModel)?.OnWindowActivated();
        PropertyChanged += OnWindowPropertyChanged;
        Closed += (_, _) =>
        {
            PropertyChanged -= OnWindowPropertyChanged;
            ProfileToast.Dismiss();
            (DataContext as MainViewModel)?.Dispose();
        };
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_allowClose) return;
        if (e.Property != IsVisibleProperty && e.Property != WindowStateProperty) return;
        bool active = IsVisible && WindowState != WindowState.Minimized;
        if (DataContext is MainViewModel vm)
            vm.SetWindowActive(active);
        if (!active && !IsVisible)
            Dispatcher.UIThread.Post(MemoryOptimizer.TrimBackgroundMemory, DispatcherPriority.ContextIdle);
    }

    /// <summary>Permit a real close — used by the tray's Quit. Without it, closing hides to the tray.</summary>
    public void AllowCloseForQuit() => _allowClose = true;

    // The client area is extended under the title bar (#titlebar), so the top strip is our own drag
    // handle: left-drag moves the window; double-click toggles maximize (standard title-bar behaviour).
    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        ClampToWorkingArea();
        // Turn off Windows' pen/touch tap-feedback rings across the app — they're just visual noise on a
        // drawing-tablet UI. Per-window; gestures (e.g. right-click) still work.
        ShellPenFeedback.DisableFor(this);
    }

    /// <summary>
    /// Shrink + re-center the window when the default size doesn't fit the current screen's working
    /// area. A 1080p display at 150% scale is only 1280x720 logical — less than the default height
    /// once the taskbar and title bar are subtracted — so without this the top edge sits above the
    /// screen and the bottom hides under the taskbar (#274).
    /// </summary>
    private void ClampToWorkingArea()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is null) return;

        var scaling = screen.Scaling;
        var wa = screen.WorkingArea;        // physical pixels, excludes the taskbar
        var workW = wa.Width / scaling;     // logical (DIPs)
        var workH = wa.Height / scaling;

        // Headroom so the title bar and window edges stay comfortably reachable.
        var maxW = Math.Max(MinWidth, workW - 24);
        var maxH = Math.Max(MinHeight, workH - 48);

        var newW = Math.Min(Width, maxW);
        var newH = Math.Min(Height, maxH);
        if (newW >= Width && newH >= Height) return;   // already fits

        Width = newW;
        Height = newH;

        // Re-center within the working area (Position is in physical pixels).
        Position = new PixelPoint(
            wa.X + (int)((wa.Width - newW * scaling) / 2),
            wa.Y + (int)((wa.Height - newH * scaling) / 2));
    }

    /// <summary>Surface the window from a hidden/minimized state and focus it. Used by the tray click
    /// and by a second app instance asking the running one to come forward (#191).</summary>
    public void BringToFront()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow ??= this;
        Show();
        WindowState = WindowState.Normal;
        Activate();
        // On macOS the window comes forward within the app, but the app itself stays behind whichever one
        // is active, so a second launch would appear to do nothing.
        if (OperatingSystem.IsMacOS()) Services.MacObjC.ActivateApp();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_allowClose)
        {
            // Close minimizes to the tray instead of exiting; Quit is via the tray menu (#72).
            e.Cancel = true;
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                AppSettings.Set("TrayHintShown", "true");
                _ = ShowTrayHintThenHide();
            }
            else
            {
                Hide();
            }
        }
        base.OnClosing(e);
    }

    private async Task ShowTrayHintThenHide()
    {
        await Dialogs.ShowMessageAsync(
            "Still running in the tray",
            "OpenTabletArtist is still running in the system tray. Click the tray icon to reopen it, " +
            "or right-click it and choose Quit to exit.",
            this);
        Hide();
    }

    // ── Developer screenshots (#437) ──────────────────────────────────────────────────────────────

    // Capture the whole window UI (backdrop + page menu + the current page), not just the content host —
    // rendering the content alone drops the backdrop and leaves cards floating on transparent.
    private Control? RootVisual => Content as Control;

    // The footer's on-page capture control: render whatever page is currently shown.
    private void OnCapturePage(object? sender, RoutedEventArgs e)
    {
        var ds = DeveloperSettings.Instance;
        var result = RootVisual is { } v
            ? PageScreenshot.Capture(v, RenderScaling, "page", ds.ScreenshotFormat,
                ds.CaptureSaveToFile, ds.CaptureCopyToClipboard)
            : default;

        if (ds.CaptureCopyToClipboard && !result.Copied)
            ProfileToast.Show(ClipboardImage.FailureHint, "IconAlert");

        var (ok, label) = FlashOutcome(ds.CaptureSaveToFile, ds.CaptureCopyToClipboard, result);
        _ = FlashCaptureButton(ok, label);
    }

    internal static (bool Ok, string Label) FlashOutcome(bool saveRequested, bool copyRequested, CaptureResult result)
    {
        if (!saveRequested && !copyRequested) return (false, "Off");
        if (result.SavedFiles > 0 && result.Copied) return (true, "Saved & copied");
        if (result.Copied && !saveRequested) return (true, "Copied");
        if (result.SavedFiles > 0 && !copyRequested) return (true, "Saved");
        if (result.SavedFiles > 0) return (true, "Saved");
        return (false, "Failed");
    }

    // Briefly confirm the capture on the button itself (no room for a status line in the footer).
    private async Task FlashCaptureButton(bool ok, string label)
    {
        var original = CapturePageButton.Content;
        CapturePageButton.Content = FlashContent(ok, label);
        await Task.Delay(1100);
        CapturePageButton.Content = original;
    }

    // Icon + label built in code, since the content is swapped transiently (#551).
    private static Control FlashContent(bool ok, string label)
    {
        var brushKey = ok ? "TextPrimaryBrush" : "ErrorBrush"; // #593: success is the check icon, not green
        var brush = Application.Current?.TryFindResource(brushKey, out var b) == true && b is IBrush ib
            ? ib : Brushes.Gray;
        var geo = Application.Current?.TryFindResource(ok ? "IconCheckCircle" : "IconAlertCircle",
            out var g) == true ? g as Geometry : null;
        return new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                new PathIcon { Data = geo, Width = 13, Height = 13, Foreground = brush,
                               VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
                new TextBlock { Text = label, Foreground = brush,
                                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
            },
        };
    }

    /// <summary>Navigate every page in turn (Home, root nav leaves, each ADVANCED sub-tab), saving a
    /// screenshot of each into one fresh timestamped sub-folder, then restore the original page. Returns
    /// how many were saved and the folder they went to. Driven from the Developer tab's "Screenshot all
    /// pages" button (which owns the visual + the shell it navigates).</summary>
    public async Task<(int Count, string Directory)> CaptureAllPagesAsync()
    {
        if (DataContext is not MainViewModel vm || RootVisual is not { } visual)
            return (0, PageScreenshot.Directory());
        double scale = RenderScaling;
        var format = DeveloperSettings.Instance.ScreenshotFormat;
        var dir = PageScreenshot.CreateSweepDirectory();
        var originalPage = vm.CurrentPage;
        var originalTab = vm.Advanced.SelectedTab;
        // Settings' tab was not restored, so a sweep started from Theme ended on Dev (#690).
        var originalSettingsTab = vm.Settings.SelectedTab;
        int saved = 0;
        try
        {
            foreach (var (slug, navigate) in vm.ScreenshotTargets())
            {
                navigate();
                await Task.Delay(240); // let the page bind + lay out + a frame compose before rendering

                // Whatever is on screen may divide again — the tablet and pen pages' tab menus, and the
                // Theme and Dev subtab rails. Capture each, then put the selected one back. Found through
                // ITabbedContent in the visual tree rather than by testing the page VM's type: the old
                // check was "CurrentPage is TabletPageViewModel, then find a TabletDetailView", which the
                // Pen page passed and then failed — PenPageViewModel derives from TabletPageViewModel but
                // the view is PenDetailView — so Pen quietly got one shot of whichever tab was open (#690).
                if (this.GetVisualDescendants().OfType<ITabbedContent>().FirstOrDefault() is { } tabbed)
                {
                    var tabs = tabbed.VisibleTabButtons();
                    var selected = tabs.FirstOrDefault(t => t.IsChecked == true);
                    foreach (var tab in tabs)
                    {
                        tab.IsChecked = true;
                        await Task.Delay(200);
                        if (PageScreenshot.RenderTo(visual, scale, $"{slug}-{TabSlug(tab)}", dir, format) > 0) saved++;
                    }
                    if (selected != null) selected.IsChecked = true;
                    continue;
                }

                if (PageScreenshot.RenderTo(visual, scale, slug, dir, format) > 0) saved++;
            }
        }
        finally
        {
            vm.Advanced.SelectedTab = originalTab;
            vm.Settings.SelectedTab = originalSettingsTab;
            vm.CurrentPage = originalPage;
        }
        return (saved, dir);
    }

    private static string TabSlug(RadioButton tab) =>
        (tab.Content?.ToString() ?? "tab").ToLowerInvariant().Replace(' ', '-');
}
