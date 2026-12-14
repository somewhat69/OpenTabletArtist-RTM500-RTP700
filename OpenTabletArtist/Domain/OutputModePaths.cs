using System;

namespace OpenTabletArtist.Domain;

/// <summary>
/// Shared helpers for recognizing and selecting OpenTabletDriver output mode paths across Windows,
/// Linux, and macOS.
/// </summary>
public static class OutputModePaths
{
    public const string WinInkAbsoluteModePath = "VoiDPlugins.OutputMode.WinInkAbsoluteMode";
    public const string WinInkRelativeModePath = "VoiDPlugins.OutputMode.WinInkRelativeMode";
    public const string WindowsPenPointerModePath = OtdHealth.WindowsPenOutput.WindowsPenPointerModePath;
    public const string NativeAbsoluteModePath = "OpenTabletDriver.Desktop.Output.AbsoluteMode";
    public const string NativeRelativeModePath = "OpenTabletDriver.Desktop.Output.RelativeMode";
    public const string LinuxArtistModePath = "OpenTabletDriver.Desktop.Output.LinuxArtistMode";

    /// <summary>
    /// True for absolute positioning modes, including VoiD's <c>WinInkAbsoluteMode</c>,
    /// <c>WindowsPenPointerOutputMode</c>, OTD's native <c>AbsoluteMode</c>, and <c>LinuxArtistMode</c>
    /// (OTD's default pressure/tilt virtual tablet on Linux).
    /// </summary>
    public static bool IsAbsolute(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        (path.Contains("Absolute", StringComparison.OrdinalIgnoreCase)
         || OtdHealth.WindowsPenOutput.IsPenPointerMode(path)
         || path.EndsWith(".LinuxArtistMode", StringComparison.OrdinalIgnoreCase)
         || path.Equals("LinuxArtistMode", StringComparison.OrdinalIgnoreCase));

    /// <summary>True for relative (mouse-like) output modes.</summary>
    public static bool IsRelative(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        path.Contains("Relative", StringComparison.OrdinalIgnoreCase);

    /// <summary>True for VoiDPlugins Windows Ink output modes.</summary>
    public static bool IsWinInk(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        path.Contains("WinInk", StringComparison.OrdinalIgnoreCase);

    /// <summary>True for the Windows Pen Pointer output mode (used on Windows ARM64).</summary>
    public static bool IsWindowsPenPointer(string? path) =>
        OtdHealth.WindowsPenOutput.IsPenPointerMode(path);

    /// <summary>True for any Windows pen output mode delivering pressure and tilt (Windows Ink or Windows Pen Pointer).</summary>
    public static bool IsWindowsPenOutput(string? path) =>
        IsWinInk(path) || IsWindowsPenPointer(path);

    /// <summary>
    /// Resolves the preferred OTD output mode path for the requested movement direction on the host OS.
    /// Windows Pen Pointer has no relative mode, so Relative falls back to OTD's native RelativeMode when
    /// <paramref name="preferPenPointer"/> is set.
    /// </summary>
    public static string PreferredMode(bool absolute, bool disableWinInk, bool isWindows, bool isLinux,
        bool preferPenPointer = false)
    {
        if (!isWindows || disableWinInk)
            return absolute ? (isLinux ? LinuxArtistModePath : NativeAbsoluteModePath) : NativeRelativeModePath;

        if (preferPenPointer)
            return absolute ? WindowsPenPointerModePath : NativeRelativeModePath;

        return absolute ? WinInkAbsoluteModePath : WinInkRelativeModePath;
    }
}
