using System.Runtime.InteropServices;

namespace OtdHealth;

/// <summary>
/// Shared constants and predicates for Windows pen-output plugins (<c>Windows Ink</c> on x64 and
/// <c>Windows Pen Pointer</c> on ARM64, where the x64 VMulti kernel driver cannot run natively).
/// </summary>
public static class WindowsPenOutput
{
    /// <summary>Plugin display and folder name for the VMulti-backed Windows Ink plugin.</summary>
    public const string WinInkPluginName = "Windows Ink";

    /// <summary>BundledPlugins subfolder holding the offline Windows Ink copy.</summary>
    public const string WinInkBundleFolder = "WindowsInk";

    /// <summary>OTD output mode type path for Windows Ink Absolute mode.</summary>
    public const string WinInkAbsoluteModePath = "VoiDPlugins.OutputMode.WinInkAbsoluteMode";

    /// <summary>OTD output mode type path for Windows Ink Relative mode.</summary>
    public const string WinInkRelativeModePath = "VoiDPlugins.OutputMode.WinInkRelativeMode";

    /// <summary>Plugin display and folder name for the driverless Windows Pen Pointer plugin.</summary>
    public const string WindowsPenPointerPluginName = "Windows Pen Pointer";

    /// <summary>BundledPlugins subfolder holding the offline Windows Pen Pointer copy.</summary>
    public const string WindowsPenPointerBundleFolder = "WindowsPenPointer";

    /// <summary>OTD output mode type path for Windows Pen Pointer (absolute only).</summary>
    public const string WindowsPenPointerModePath = "VoiDPlugins.OutputMode.WindowsPenPointerOutputMode";

    /// <summary>True when running natively on Windows ARM64, where Windows Pen Pointer replaces VMulti + Windows Ink.</summary>
    public static bool IsWindowsArm64 =>
        OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    /// <summary>Expected daemon plugin folder/metadata name for the active Windows pen-output method.</summary>
    public static string DefaultPluginName(bool usePenPointer) =>
        usePenPointer ? WindowsPenPointerPluginName : WinInkPluginName;

    /// <summary>Subfolder name under <c>BundledPlugins/</c> for the active Windows pen-output method.</summary>
    public static string DefaultBundleFolder(bool usePenPointer) =>
        usePenPointer ? WindowsPenPointerBundleFolder : WinInkBundleFolder;

    /// <summary>Default absolute OTD output mode type path for the active Windows pen-output method.</summary>
    public static string DefaultAbsoluteModePath(bool usePenPointer) =>
        usePenPointer ? WindowsPenPointerModePath : WinInkAbsoluteModePath;

    /// <summary>True when <paramref name="outputModePath"/> is Windows Pen Pointer.</summary>
    public static bool IsPenPointerMode(string? outputModePath) =>
        string.Equals(outputModePath, WindowsPenPointerModePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="outputModePath"/> is a Windows Ink mode.</summary>
    public static bool IsWinInkMode(string? outputModePath) =>
        !string.IsNullOrWhiteSpace(outputModePath)
        && outputModePath.Contains("WinInk", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="outputModePath"/> delivers pen pressure/tilt on Windows (Windows Ink or Windows Pen Pointer).</summary>
    public static bool IsWindowsPenOutputMode(string? outputModePath) =>
        IsPenPointerMode(outputModePath) || IsWinInkMode(outputModePath);
}
