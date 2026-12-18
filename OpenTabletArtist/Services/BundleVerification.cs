using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OpenTabletArtist.Domain;
using OtdHealth;

namespace OpenTabletArtist.Services;

/// <summary>
/// Checks that a published build can actually find the things it ships with (#741).
///
/// This deliberately goes through the app's own resolution logic — <see cref="DaemonExePaths"/>,
/// <see cref="WindowsInkBundledInstaller"/>, <see cref="PressurePluginInstaller"/> — rather than
/// re-listing expected paths. A release can contain every file and still be broken if the app looks
/// somewhere else for them, and a check that re-implements the lookup would agree with itself while the
/// product failed. The release workflow runs this against the packaged output, under an isolated
/// user-data root, so a bundle that would greet users with a missing daemon fails the release instead.
/// </summary>
public static class BundleVerification
{
    /// <summary>One thing that was looked for, where, and whether it was there.</summary>
    public readonly record struct Check(string Name, string Path, bool Ok, string? Detail = null);

    /// <summary>
    /// Runs every check against a published layout rooted at <paramref name="baseDir"/>.
    /// Pure with respect to the app: it reads the filesystem but changes nothing and starts no daemon.
    /// </summary>
    public static IReadOnlyList<Check> Run(string baseDir, bool? requireWindowsComponents = null,
        bool? requireWindowsArm64 = null)
    {
        var checks = new List<Check>();
        bool checkWindows = requireWindowsComponents ?? OperatingSystem.IsWindows();
        bool isWindowsArm64 = requireWindowsArm64 ?? WindowsPenOutput.IsWindowsArm64;

        // The daemon, found the way the app finds it at startup, and readable for the version gate.
        var daemon = DaemonExePaths.BundledPath(baseDir);
        var daemonOk = false;
        string? daemonDetail;
        if (!File.Exists(daemon))
        {
            daemonDetail = "the app would fall back to an installed OTD, or none at all";
        }
        else
        {
            var actualVersion = DaemonVersion.Read(daemon);
            var expectedVersion = HealthService.ExpectedOtdVersion;
            var gate = OtdVersion.Gate(actualVersion, expectedVersion);
            if (OtdVersion.Blocks(gate))
            {
                daemonDetail = DaemonVersionCopy.Refusal(gate, actualVersion, expectedVersion)
                    ?? "the bundled daemon version does not match OpenTabletArtist";
            }
            else
            {
                daemonOk = true;
                daemonDetail = null;
            }
        }
        checks.Add(new Check("Bundled daemon", daemon, daemonOk, daemonDetail));

        // The pen-dynamics plugin: raw DLL (Windows/Linux) or zipped resource bundle inside macOS .app.
        var dynamics = Path.Combine(baseDir, "BundledPlugins", PressurePluginPaths.PluginFolderName,
            PressurePluginPaths.DllName);
        if (File.Exists(dynamics))
        {
            checks.Add(new Check("Pen Dynamics plugin", dynamics, true));
        }
        else if (PressurePluginPaths.ArchiveCandidates(baseDir).FirstOrDefault(File.Exists) is { } archivePath)
        {
            var (ok, detail) = VerifyDynamicsArchive(archivePath);
            checks.Add(new Check("Pen Dynamics plugin", archivePath, ok, detail));
        }
        else
        {
            checks.Add(new Check("Pen Dynamics plugin", dynamics, false,
                "pressure curves and smoothing would be unavailable"));
        }

        if (checkWindows)
        {
            // Pen-output plugins: ARM64 ships Windows Pen Pointer; x64 ships both Windows Ink (default)
            // and Windows Pen Pointer (so users can switch to Barrel Rotation / driverless output).
            if (isWindowsArm64)
            {
                checks.Add(VerifyWindowsPlugin(baseDir, usePenPointer: true));
            }
            else
            {
                checks.Add(VerifyWindowsPlugin(baseDir, usePenPointer: false));
                checks.Add(VerifyWindowsPlugin(baseDir, usePenPointer: true));
            }

            // VMulti is only bundled/used on x64; ARM64 injects natively through Windows Pen Pointer.
            if (!isWindowsArm64)
            {
                var vmulti = Path.Combine(baseDir, "Bundled", "VMulti.Driver.zip");
                checks.Add(new Check("VMulti driver", vmulti, File.Exists(vmulti),
                    File.Exists(vmulti) ? null : "Windows Ink would have no virtual device to inject through"));

                var digest = Path.Combine(baseDir, "Bundled", VMultiInstaller.PackageDigestFileName);
                if (File.Exists(vmulti))
                {
                    if (!File.Exists(digest))
                    {
                        checks.Add(new Check("VMulti digest", digest, false,
                            "the archive would be installed without an integrity check"));
                    }
                    else
                    {
                        var recorded = File.ReadAllText(digest).Trim();
                        var ok = VMultiInstaller.VerifyArchive(vmulti, recorded);
                        checks.Add(new Check("VMulti digest", digest, ok, ok
                            ? null
                            : "the recorded digest does not match the bundled archive, so every install would be refused"));
                    }
                }
            }
        }

        return checks;
    }

    private static Check VerifyWindowsPlugin(string baseDir, bool usePenPointer)
    {
        var pluginName = WindowsPenOutput.DefaultPluginName(usePenPointer);
        var pluginLabel = $"{pluginName} plugin";
        var pluginDir = Path.Combine(baseDir, "BundledPlugins", WindowsPenOutput.DefaultBundleFolder(usePenPointer));
        var pluginManifest = Path.Combine(pluginDir, "metadata.json");
        if (!File.Exists(pluginManifest))
        {
            return new Check(pluginLabel, pluginManifest, false,
                $"offline install of {pluginName} would be unavailable");
        }

        var metadata = WindowsInkBundledInstaller.ReadBundleMetadata(pluginDir);
        if (metadata?.SupportedDriverVersion == null)
        {
            return new Check(pluginLabel, pluginManifest, false,
                "its manifest is unreadable or declares no supported driver version");
        }

        var otd = WindowsInkPluginService.OtdVersion;
        var ok = metadata.IsSupportedBy(otd);
        return new Check(pluginLabel, pluginManifest, ok, ok
            ? null
            : $"v{metadata.PluginVersion} does not support the bundled OpenTabletDriver {otd}");
    }

    private static (bool Ok, string? Detail) VerifyDynamicsArchive(string archivePath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(archivePath);
            return zip.GetEntry(PressurePluginPaths.DllName) != null
                ? (true, null)
                : (false, $"compressed bundle does not contain {PressurePluginPaths.DllName}");
        }
        catch
        {
            return (false, "compressed Pen Dynamics bundle archive is unreadable");
        }
    }

    /// <summary>Human-readable report. Names every problem, since a bundle is usually wrong in more than
    /// one way and fixing them one release at a time would be absurd.</summary>
    public static string Report(IReadOnlyList<Check> checks)
    {
        var text = new StringBuilder();
        text.AppendLine($"OpenTabletArtist bundle verification — {AppContext.BaseDirectory}");
        foreach (var c in checks)
        {
            text.AppendLine($"  [{(c.Ok ? "ok" : "MISSING")}] {c.Name}: {c.Path}");
            if (!c.Ok && c.Detail != null)
                text.AppendLine($"           → {c.Detail}");
        }

        var failed = 0;
        foreach (var c in checks) if (!c.Ok) failed++;
        text.AppendLine(failed == 0
            ? $"All {checks.Count} components present and consistent."
            : $"{failed} of {checks.Count} components missing or inconsistent.");
        return text.ToString();
    }
}
