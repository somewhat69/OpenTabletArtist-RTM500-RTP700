using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using OpenTabletArtist.Helpers;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OtdInterop;

namespace OpenTabletArtist;

public partial class App : Application
{
    // Hold a reference so the tray icon isn't garbage-collected (#72).
    private AppTray? _tray;

    public override void Initialize()
    {
        // The macOS app-menu title + about-panel name. Without this Avalonia shows "Avalonia Application".
        // No effect on Windows/Linux. Set before XAML load so it's in place when the native menu is built.
        Name = "OpenTabletArtist";
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Apply the saved Light/Dark/System theme before the window is shown (#139).
        ThemeService.ApplySaved();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Closing the window hides it to the tray and the app keeps running, so we own exit
            // explicitly (the tray's Quit calls Shutdown). (#72)
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var vm = new MainViewModel();
            var detachToasts = WireProfileToasts(vm);

            Func<MainWindow> getOrCreateWindow;
            Func<MainWindow?> peekWindow;
            Action? detachTrim = null;

            // On Windows tray-only startup (--background), skip building MainWindow (visual tree,
            // Skia surface, backdrop glow layers, SakuraPetals) until the user opens it from the
            // tray, second-instance activation, or a modal dialog.
            if (Program.LaunchInBackground && OperatingSystem.IsWindows())
            {
                (getOrCreateWindow, peekWindow) = CreateLazyWindow(() =>
                {
                    var window = new MainWindow(vm);
                    desktop.MainWindow ??= window;
                    return window;
                });
                Dialogs.SetMainWindowFallback(() => getOrCreateWindow());
            }
            else
            {
                var window = new MainWindow(vm);
                AttachMainWindow(
                    window,
                    w => desktop.MainWindow = w,
                    () => desktop.MainWindow,
                    Program.LaunchInBackground);
                getOrCreateWindow = () => window;
                peekWindow = () => window;
            }

            if (Program.LaunchInBackground)
            {
                void TrimOnceAfterInitialLoad()
                {
                    vm.DeviceData.DataLoaded -= TrimOnceAfterInitialLoad;
                    if (peekWindow() is not { IsVisible: true })
                        Dispatcher.UIThread.Post(MemoryOptimizer.TrimBackgroundMemory, DispatcherPriority.ContextIdle);
                }
                vm.DeviceData.DataLoaded += TrimOnceAfterInitialLoad;
                detachTrim = () => vm.DeviceData.DataLoaded -= TrimOnceAfterInitialLoad;
            }

            _tray = new AppTray(desktop, getOrCreateWindow, peekWindow, vm.Connection, vm.DeviceData,
                vm.SettingsCoordinator, vm.ResolveUnsavedSettingsAsync, vm.CloseSessionAsync,
                vm.PrepareDaemonStopAsync, vm.Presets, vm.ProfileSwitch);

            // Remove the tray icon and dispose session/hotkeys even when quitting straight from
            // background tray mode without ever creating MainWindow (#58).
            desktop.Exit += (_, _) =>
            {
                detachTrim?.Invoke();
                detachToasts();
                Dialogs.SetMainWindowFallback(null);
                ProfileToast.Dismiss();
                _tray?.Dispose();
                vm.Dispose();
            };

            // When a second instance is launched, it signals this (primary) one to surface instead of
            // opening a duplicate window (#191). The signal arrives off the UI thread — marshal first.
            Program.Instance.ListenForActivation(() =>
                Dispatcher.UIThread.Post(() => getOrCreateWindow().BringToFront()));

            // The opt-in daily update check. Posted at idle priority so it never delays the window, and
            // it does nothing at all unless the artist switched it on.
            Dispatcher.UIThread.Post(() => _ = vm.Dashboard.About.AutoCheckForUpdatesAsync(),
                DispatcherPriority.ContextIdle);
        }

        base.OnFrameworkInitializationCompleted();
    }

    internal static (Func<TWindow> GetOrCreate, Func<TWindow?> Peek) CreateLazyWindow<TWindow>(Func<TWindow> factory)
        where TWindow : class
    {
        TWindow? created = null;
        return (
            () => created ??= factory(),
            () => created);
    }

    private static Action WireProfileToasts(MainViewModel vm)
    {
        var switchSub = vm.ProfileSwitch;
        var cycleSub = vm.MonitorCycle;
        var stripSub = vm.TouchStripModes;

        // The optional HUD draws through the same toast window, in its pill form.
        ActionHud.Presenter = ProfileToast.ShowPill;

        void OnSwitched(string? snapshot)
        {
            bool automatic = switchSub.LastSwitchWasAutomatic; // read now; the post runs later
            Dispatcher.UIThread.Post(() =>
            {
                if (automatic && snapshot != null) ProfileToast.ShowPill($"Preset: {snapshot}", "IconApplication");
                else ProfileToast.Show(snapshot == null ? "Restored saved settings" : $"Switched to “{snapshot}”");
            });
        }
        void OnDefaultsLoaded() => Dispatcher.UIThread.Post(() => ProfileToast.Show("Switched to the default settings"));
        void OnAutoSwitchSkipped(string snapshot) => Dispatcher.UIThread.Post(() =>
            ProfileToast.ShowPill($"Kept your unsaved changes; “{snapshot}” not loaded", "IconApplication"));
        void OnStripCycled(string message) => Dispatcher.UIThread.Post(() => ProfileToast.Show(message, "IconButtonPointer"));
        void OnSwitchFailed(string snapshot) => Dispatcher.UIThread.Post(() =>
            ProfileToast.Show($"Couldn't load preset “{snapshot}”"));
        void OnRestoreFailed(SettingsRestoreStatus status) => Dispatcher.UIThread.Post(() => ProfileToast.Show(status switch
        {
            SettingsRestoreStatus.SourceUnavailable => "Couldn't restore — saved settings unreadable",
            SettingsRestoreStatus.Disconnected => "Couldn't restore — not connected",
            _ => "Couldn't restore your saved settings",
        }));
        void OnMonitorCycled(string message) => Dispatcher.UIThread.Post(() => ProfileToast.Show(message));

        switchSub.Switched += OnSwitched;
        switchSub.SwitchedToDefaults += OnDefaultsLoaded;
        switchSub.SwitchFailed += OnSwitchFailed;
        switchSub.RestoreFailed += OnRestoreFailed;
        switchSub.AutoSwitchSkipped += OnAutoSwitchSkipped;
        cycleSub.Cycled += OnMonitorCycled;
        stripSub.Cycled += OnStripCycled;

        return () =>
        {
            switchSub.Switched -= OnSwitched;
            switchSub.SwitchedToDefaults -= OnDefaultsLoaded;
            switchSub.SwitchFailed -= OnSwitchFailed;
            switchSub.RestoreFailed -= OnRestoreFailed;
            switchSub.AutoSwitchSkipped -= OnAutoSwitchSkipped;
            cycleSub.Cycled -= OnMonitorCycled;
            stripSub.Cycled -= OnStripCycled;
            ActionHud.Presenter = null;
        };
    }

    internal static void AttachMainWindow(
        IClassicDesktopStyleApplicationLifetime desktop,
        Window window,
        bool background) =>
        AttachMainWindow(window, w => desktop.MainWindow = w, () => desktop.MainWindow, background);

    internal static void AttachMainWindow(
        Window window,
        Action<Window> assignMainWindow,
        Func<Window?> getMainWindow,
        bool launchInBackground)
    {
        if (!launchInBackground)
        {
            assignMainWindow(window);
            window.Show();
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (getMainWindow() is null)
                assignMainWindow(window);
        }, DispatcherPriority.Background);
    }
}
