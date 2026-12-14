using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Reflection.Metadata;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Services;

/// <summary>
/// Reads the locally installed "Windows Ink" plugin metadata and queries the
/// official OTD Plugin-Repository for the latest compatible release. The actual
/// install/uninstall is performed by the daemon (see <see cref="DaemonClient"/>);
/// this service only deals with metadata.
/// </summary>
public class WindowsInkPluginService
{
    /// <summary>Folder/metadata name used by the x64 Windows Ink plugin (matches metadata.json "Name").</summary>
    public const string PluginName = "Windows Ink";

    /// <summary>Whether this service targets the driverless Windows Pen Pointer plugin (Windows ARM64) instead of Windows Ink.</summary>
    public bool UsePenPointer { get; }

    /// <summary>Folder/metadata name of the active Windows pen-output plugin for the current host.</summary>
    public string ActivePluginName => OtdHealth.WindowsPenOutput.DefaultPluginName(UsePenPointer);

    public WindowsInkPluginService(bool? usePenPointer = null)
    {
        UsePenPointer = usePenPointer ?? OtdHealth.WindowsPenOutput.IsWindowsArm64;
    }

    /// <summary>
    /// The OpenTabletDriver version this app is built against. The daemon is built
    /// from the same submodule, so this equals the running daemon's version.
    /// </summary>
    public static Version OtdVersion =>
        OtdRelease.Version;

    /// <summary>
    /// Reads the installed plugin's metadata.json from the daemon's plugin directory.
    /// Returns null if the plugin isn't installed or the metadata can't be read.
    /// </summary>
    public PluginMetadata? ReadInstalled(string? pluginDirectory)
    {
        try { return OtdHealth.Collector.FileProbes.ReadPenOutputPlugin(pluginDirectory ?? "", ActivePluginName); }
        catch (Exception ex)
        {
            AppLog.Warn($"Couldn't read installed {ActivePluginName} metadata.", ex);
            return null;
        }
    }

    /// <summary>Full path to the installed plugin's directory (used for uninstall).</summary>
    public string GetPluginDirectoryPath(string pluginDirectory) =>
        Path.Combine(pluginDirectory, ActivePluginName);

    /// <summary>
    /// Downloads the official Plugin-Repository and returns the newest compatible release for the active
    /// Windows pen plugin. Returns a typed <see cref="PluginLookupResult"/> so callers can tell a genuine
    /// "reached it, nothing compatible" from a network or parse failure, rather than every case collapsing
    /// into null (#21).
    /// </summary>
    public async Task<PluginLookupResult> GetLatestCompatibleAsync()
    {
        try
        {
            var all = await PluginMetadataCollection.DownloadAsync();
            var metadata = WinInkUpdateState.SelectNewestCompatible(all, OtdVersion, ActivePluginName);
            return metadata != null ? PluginLookupResult.Found(metadata) : PluginLookupResult.NoCompatibleRelease;
        }
        catch (Exception ex)
        {
            // Distinguish "couldn't reach the repo" from "reached it but couldn't read it" (#21). The typed
            // result drops the exception detail, so keep it in the log for diagnosing a failing check.
            AppLog.Warn($"{ActivePluginName} plugin repository lookup failed.", ex);
            return PluginLookupResult.FromException(ex);
        }
    }

    /// <summary>True if the installed plugin declares support for the current OTD version.</summary>
    public static bool IsCompatible(PluginMetadata metadata) =>
        metadata.IsSupportedBy(OtdVersion);
}
