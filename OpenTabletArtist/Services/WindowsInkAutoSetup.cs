using System;
using System.Threading.Tasks;

namespace OpenTabletArtist.Services;

/// <summary>
/// Makes Windows Ink "just work" so the user never has to learn about it: silently installs the
/// Windows Ink plugin when it's missing, and switches any detected tablet that isn't already on a
/// Windows Ink mode onto Windows Ink Absolute. The mode switch is gated on VMulti being functional
/// (enabling Windows Ink without it breaks the pointer) and the plugin being present (the mode's plugin
/// must exist). Respects per-tablet opt-outs when the user deliberately chose another output mode (#380).
/// Runs only on a connected, app-owned daemon; everything is best-effort so a failure just
/// leaves the existing manual controls (Advanced → Windows Ink Plugin, the tablet's Fix button) in play.
/// </summary>
public sealed class WindowsInkAutoSetup : System.IDisposable
{
    private readonly AppSession _session;
    private readonly SetupActions _setup;
    private readonly bool _usePenPointer;
    private readonly WindowsInkPluginService _winInk;
    private readonly WindowsInkBundledInstaller _bundled;
    private readonly WindowsInkPluginService _penPointerService = new(usePenPointer: true);
    private readonly WindowsInkBundledInstaller _penPointerBundled = new(usePenPointer: true);
    private readonly HealthService _health;

    private bool _busy;
    private int _installAttempts; // bounded retries per session (#397)

    public WindowsInkAutoSetup(AppSession session, HealthService health, bool? usePenPointer = null)
    {
        _session = session;
        _health = health;
        _usePenPointer = usePenPointer ?? OtdHealth.WindowsPenOutput.IsWindowsArm64;
        _winInk = new WindowsInkPluginService(_usePenPointer);
        _bundled = new WindowsInkBundledInstaller(_usePenPointer);
        _setup = new SetupActions(session, session, _usePenPointer);
        _session.DataLoaded += OnDataLoaded;
        _session.PropertyChanged += OnSessionPropertyChanged;
    }

    private void OnSessionPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // Fresh connect → allow another install attempt (#397).
        if (e.PropertyName == nameof(AppSession.IsConnected) && _session.IsConnected)
            _installAttempts = 0;
    }

    private async void OnDataLoaded()
    {
        if (!OperatingSystem.IsWindows()) return;
        // Skip while a previous pass is still applying (each apply reloads → re-fires DataLoaded), and
        // never touch a daemon this app didn't start. Only bother once a tablet is actually present.
        //
        // Positive ownership, not "not foreign" (#742): this installs a plugin and changes the output
        // mode, so on a daemon OTA can't identify it would be reconfiguring someone else's driver.
        if (_busy || !_session.IsConnected || !_session.IsAppOwnedDaemon || !_session.HasTablet) return;
        _busy = true;
        try
        {
            await EnsurePluginInstalledAsync();
            await EnsureWindowsInkEnabledAsync();
        }
        catch { /* best-effort — manual controls remain as a fallback */ }
        finally { _busy = false; }
    }

    private async Task EnsurePluginInstalledAsync()
    {
        bool needPrimary = _winInk.ReadInstalled(_session.PluginDirectory) == null;
        bool needSecondaryPenPointer = !_usePenPointer && ShouldInstallBundledPenPointer(_session.PluginDirectory);
        if (!needPrimary && !needSecondaryPenPointer) return;
        if (_installAttempts >= 3) return; // bounded retries (#397)
        _installAttempts++;

        if (needPrimary)
            await EnsureOnePluginInstalledAsync(_winInk, _bundled, preferBundledFirst: _usePenPointer);

        // On x64, also install our patched bundled Windows Pen Pointer plugin so users can switch
        // any tablet to Windows Pen Pointer (e.g. for Barrel Rotation or driverless use) right away.
        if (needSecondaryPenPointer)
            await EnsureOnePluginInstalledAsync(_penPointerService, _penPointerBundled, preferBundledFirst: true);
    }

    private bool ShouldInstallBundledPenPointer(string pluginDirectory)
    {
        var installed = _penPointerService.ReadInstalled(pluginDirectory);
        if (installed == null) return true;
        var bundledDir = WindowsInkBundledInstaller.BundleDirectory(usePenPointer: true);
        var bundledMeta = bundledDir != null ? WindowsInkBundledInstaller.ReadBundleMetadata(bundledDir) : null;
        return bundledMeta?.PluginVersion != null
            && installed.PluginVersion != null
            && bundledMeta.PluginVersion > installed.PluginVersion;
    }

    private async Task EnsureOnePluginInstalledAsync(
        WindowsInkPluginService service,
        WindowsInkBundledInstaller bundled,
        bool preferBundledFirst)
    {
        // For our patched Windows Pen Pointer build, prefer the bundled plugin first because it adds
        // cursor-safe hover mouse-button support (IMouseButtonHandler) over upstream 0.5.6.
        if (preferBundledFirst)
        {
            var bundledOutcome = bundled.EnsureInstalled(_session.PluginDirectory);
            if (bundledOutcome is PluginInstallOutcome.Installed or PluginInstallOutcome.Updated)
            {
                await PluginInstallApplier.ApplyAsync(_session, bundledOutcome);
                return;
            }
        }

        // Online first (newest compatible from the plugin repo), then the copy bundled with the app.
        var latest = await service.GetLatestCompatibleAsync();
        if (latest.Metadata is { } release && await _session.Daemon.DownloadPluginAsync(release))
        {
            await _session.Daemon.LoadPluginsAsync();
            return;
        }
        var outcome = bundled.EnsureInstalled(_session.PluginDirectory);
        await PluginInstallApplier.ApplyAsync(_session, outcome);
    }

    private async Task EnsureWindowsInkEnabledAsync()
    {
        // On x64, both are prerequisites for Windows Ink to actually deliver pressure/tilt: the plugin
        // provides the output mode, and VMulti is the virtual device it injects through. On Windows ARM64,
        // Windows Pen Pointer injects directly via the OS synthetic pointer API without VMulti.
        if (_winInk.ReadInstalled(_session.PluginDirectory) == null) return;
        if (!_usePenPointer && !await VMultiIsFunctionalAsync()) return;

        // Delegate the mode-set to the shared SetupActions path (the same one the manual "enable" button
        // uses), passing a filter so tablets the user deliberately opted out of Windows Ink are skipped (#380/#406).
        await _setup.SetDetectedTabletsToWindowsInkAsync(t => !WinInkAutoOptOut.IsOptedOut(t));
    }

    /// <summary>Whether the virtual pen has a working HID control channel, from the shared health report
    /// rather than a probe of our own, so this agrees with Home and the VMulti page. Waits for the
    /// collection this data load started: acting on an older report would read VMulti as missing on the
    /// first load after connecting, and nothing re-runs this until the next data load.</summary>
    internal async Task<bool> VMultiIsFunctionalAsync() =>
        VMultiStatus.From(await _health.LatestAnalysisAsync()).Functional;

    public void Dispose()
    {
        _session.DataLoaded -= OnDataLoaded;
        _session.PropertyChanged -= OnSessionPropertyChanged;
    }
}
