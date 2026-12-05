using System.Diagnostics;

namespace OtdInterop;

/// <summary>
/// Resolves daemon process executables across platforms, including Linux installs where kernel
/// <c>comm</c> names truncate at 15 characters (<c>OpenTabletDrive</c>) or run via <c>dotnet</c>.
/// </summary>
public static class DaemonProcessPath
{
    private const string DefaultDaemonName = "OpenTabletDriver.Daemon";
    private const string DefaultDaemonDll = "OpenTabletDriver.Daemon.dll";

    /// <summary>Returns the daemon executable (or managed entry assembly on Linux when launched via
    /// <c>dotnet</c>), or null when it cannot be read.</summary>
    public static string? ResolveExecutablePath(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);

        string? exe = ReadMainModulePath(process);
        if (OperatingSystem.IsLinux())
        {
            exe ??= TryResolveLinuxExeLink(process.Id);
            if (exe is not null && IsDotnetHostPath(exe))
            {
                if (TryReadLinuxCmdlineDaemonPath(process.Id) is { } dllPath)
                    return dllPath;
            }
        }
        return exe;
    }

    /// <summary>True when <paramref name="process"/> is an OpenTabletDriver daemon instance, accounting
    /// for Linux 15-character <c>comm</c> truncation and <c>dotnet OpenTabletDriver.Daemon.dll</c>.</summary>
    public static bool IsDaemonProcess(Process process, string processName = DefaultDaemonName)
    {
        ArgumentNullException.ThrowIfNull(process);

        string actualName;
        try { actualName = process.ProcessName; }
        catch { return false; }

        if (string.Equals(actualName, processName, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!OperatingSystem.IsLinux()) return false;

        string truncated = processName.Length > 15 ? processName[..15] : processName;
        bool mightBeLinuxDaemon =
            string.Equals(actualName, truncated, StringComparison.OrdinalIgnoreCase)
            || IsDotnetHostName(actualName);
        if (!mightBeLinuxDaemon) return false;

        string? resolved = ResolveExecutablePath(process);
        if (string.IsNullOrEmpty(resolved)) return false;

        string fileName = Path.GetFileName(resolved);
        return string.Equals(fileName, processName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, $"{processName}.dll", StringComparison.OrdinalIgnoreCase);
    }

    internal static string? ParseLinuxCmdlineDaemonArg(byte[] cmdlineBytes, string? workingDirectory)
    {
        if (cmdlineBytes.Length == 0) return null;

        int start = 0;
        for (int i = 0; i <= cmdlineBytes.Length; i++)
        {
            if (i < cmdlineBytes.Length && cmdlineBytes[i] != 0) continue;
            if (i > start)
            {
                string arg = System.Text.Encoding.UTF8.GetString(cmdlineBytes, start, i - start);
                string file = Path.GetFileName(arg);
                if (string.Equals(file, DefaultDaemonDll, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(file, DefaultDaemonName, StringComparison.OrdinalIgnoreCase))
                {
                    return !Path.IsPathRooted(arg) && !string.IsNullOrEmpty(workingDirectory)
                        ? Path.GetFullPath(Path.Combine(workingDirectory, arg))
                        : arg;
                }
            }
            start = i + 1;
        }
        return null;
    }

    private static string? ReadMainModulePath(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch { return null; }
    }

    private static string? TryResolveLinuxExeLink(int pid)
    {
        try { return File.ResolveLinkTarget($"/proc/{pid}/exe", returnFinalTarget: true)?.FullName; }
        catch { return null; }
    }

    private static string? TryReadLinuxCmdlineDaemonPath(int pid)
    {
        try
        {
            byte[] cmdline = File.ReadAllBytes($"/proc/{pid}/cmdline");
            string? cwd = null;
            try { cwd = File.ResolveLinkTarget($"/proc/{pid}/cwd", returnFinalTarget: true)?.FullName; }
            catch { /* keep relative or empty if cwd unreadable */ }
            return ParseLinuxCmdlineDaemonArg(cmdline, cwd);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsDotnetHostPath(string path) => IsDotnetHostName(Path.GetFileName(path));

    private static bool IsDotnetHostName(string name) =>
        string.Equals(name, "dotnet", StringComparison.OrdinalIgnoreCase);
}
