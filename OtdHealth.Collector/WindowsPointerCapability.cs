using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OtdHealth.Collector;

/// <summary>
/// Whether this Windows PC can run the Windows Pen Pointer plugin (and whether sub-pixel
/// <c>CreateSyntheticPointerDevice2</c> is available), and which Windows version it is.
/// </summary>
/// <param name="SyntheticPointerDevice2">Whether <c>user32.dll</c> exports
/// <c>CreateSyntheticPointerDevice2</c> (Windows 11 24H2+ update, needed for sub-pixel precision).
/// Null when it could not be determined.</param>
/// <param name="DisplayVersion">The Windows version name, such as "26H2". For display only.</param>
/// <param name="Build">The OS build, such as 26300. For display only.</param>
/// <param name="Ubr">The update build revision, such as 10075. For display only.</param>
/// <param name="SyntheticPointerDevice">Whether <c>user32.dll</c> exports the fallback
/// <c>CreateSyntheticPointerDevice</c> (Windows 10+, pixel precision only). Null when not probed.</param>
public sealed record WindowsPointerCapability(
    bool? SyntheticPointerDevice2,
    string? DisplayVersion,
    int? Build,
    int? Ubr,
    bool? SyntheticPointerDevice = null)
{
    /// <summary>Whether the Windows Pen Pointer plugin can work here (via CreateSyntheticPointerDevice2 or fallback CreateSyntheticPointerDevice). Null when unknown.</summary>
    public bool? PenPointerSupported =>
        SyntheticPointerDevice2 == true ? true
        : SyntheticPointerDevice2 == false ? (SyntheticPointerDevice ?? false)
        : null;

    /// <summary>Whether Windows Pen Pointer has sub-pixel HIMETRIC support (<c>CreateSyntheticPointerDevice2</c>). False on Windows 10 / unpatched Windows 11 fallback.</summary>
    public bool? PenPointerSubpixelSupported =>
        SyntheticPointerDevice2 == true ? true
        : SyntheticPointerDevice2 == false ? false
        : null;

    /// <summary>The build as Windows shows it, such as "26300.10075", or null when unknown.</summary>
    public string? BuildText => Build is { } b ? (Ubr is { } u ? $"{b}.{u}" : b.ToString()) : null;

    /// <summary>"26H2 (build 26300.10075)", or whichever parts are known; empty when none are.</summary>
    public string VersionText => !string.IsNullOrWhiteSpace(DisplayVersion)
        ? (BuildText is { } b ? $"{DisplayVersion} (build {b})" : DisplayVersion!)
        : (BuildText is { } build ? $"build {build}" : "");
}

/// <summary>Reads <see cref="WindowsPointerCapability"/>. Read-only: it looks up an export and reads two
/// registry values. Nothing is created and no elevation is needed.</summary>
public static class WindowsPointerCapabilityProbe
{
    /// <summary>The export the Windows Pen Pointer plugin calls for sub-pixel pointer injection (Windows 11 24H2+).</summary>
    public const string RequiredExport = "CreateSyntheticPointerDevice2";

    /// <summary>The fallback export used on Windows 10 and earlier Windows 11 builds (pixel coordinates only, no sub-pixel support).</summary>
    public const string FallbackExport = "CreateSyntheticPointerDevice";

    private const string CurrentVersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    /// <summary>The live probe. Throws <see cref="ProbeUnavailableException"/> off Windows.</summary>
    public static WindowsPointerCapability Observe()
    {
        if (!OperatingSystem.IsWindows()) throw new ProbeUnavailableException("Windows Pen Pointer requires Windows.", true);
        return Build(HasUser32Export, ReadCurrentVersion);
    }

    /// <summary>Combines the two reads. Either may throw; a failure leaves that part unknown (null) rather
    /// than failing the probe, and never reads as "not supported".</summary>
    public static WindowsPointerCapability Build(Func<string, bool> hasUser32Export,
        Func<string, object?> readCurrentVersionValue)
    {
        bool? export2;
        bool? export1 = null;
        try
        {
            export2 = hasUser32Export(RequiredExport);
            if (export2 == false)
                export1 = hasUser32Export(FallbackExport);
        }
        catch
        {
            export2 = null;
            export1 = null;
        }

        return new(export2,
            Read(readCurrentVersionValue, "DisplayVersion") as string,
            ParseInt(Read(readCurrentVersionValue, "CurrentBuildNumber") ?? Read(readCurrentVersionValue, "CurrentBuild")),
            ParseInt(Read(readCurrentVersionValue, "UBR")),
            export1);
    }

    private static object? Read(Func<string, object?> read, string name)
    {
        try { return read(name); }
        catch { return null; }
    }

    private static int? ParseInt(object? value) => value switch
    {
        int i => i,
        string s when int.TryParse(s, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var i) => i,
        _ => null,
    };

    private static bool HasUser32Export(string name)
    {
        // user32 is always loaded in a desktop process; GetModuleHandle does not load or pin anything.
        nint module = GetModuleHandle("user32.dll");
        if (module == 0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return GetProcAddress(module, name) != 0;
    }

    private static object? ReadCurrentVersion(string name)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var key = Registry.LocalMachine.OpenSubKey(CurrentVersionKey);
        return key?.GetValue(name);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint GetModuleHandle(string moduleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
    private static extern nint GetProcAddress(nint module, string procName);
}
