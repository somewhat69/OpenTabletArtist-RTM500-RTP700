using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using OpenTabletArtist.Domain;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.Tests;

// Phase 4 (#140): reading the daemon version off its binary, with the sibling-.dll fallback a native
// apphost (macOS/Linux, no Win32 version resource) needs.
public class DaemonVersionTests : IDisposable
{
    private readonly string _dir;
    private readonly string _siblingDll;
    private readonly string _knownVersion;

    public DaemonVersionTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "ota-daemonver-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        // Any real managed assembly carries a version resource — stand in for the daemon's sibling .dll.
        var src = typeof(Newtonsoft.Json.JsonConvert).Assembly.Location;
        _siblingDll = Path.Combine(_dir, DaemonVersion.SiblingAssemblyName);
        File.Copy(src, _siblingDll);
        _knownVersion = DaemonVersion.Read(_siblingDll);
    }

    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ } }

    [Fact]
    public void Read_FromManagedAssembly_ReturnsNonEmptyVersion()
    {
        Assert.False(string.IsNullOrEmpty(_knownVersion));
        Assert.DoesNotContain('+', _knownVersion);   // SemVer build metadata stripped
    }

    [Fact]
    public void Read_NativeApphostWithNoVersionResource_FallsBackToSiblingDll()
    {
        // A native apphost has no Win32 version resource → the direct read is empty; model it with a
        // non-PE file next to the sibling .dll. Read must return the sibling's version.
        var apphost = Path.Combine(_dir, "OpenTabletDriver.Daemon");
        File.WriteAllText(apphost, "not a PE with a version resource");

        Assert.Equal(_knownVersion, DaemonVersion.Read(apphost));
    }

    [Fact]
    public void Read_NoVersionAndNoSibling_ReturnsEmpty()
    {
        // A directory with the apphost but no sibling .dll → nothing to read.
        var sub = Path.Combine(_dir, "lonely");
        Directory.CreateDirectory(sub);
        var apphost = Path.Combine(sub, "OpenTabletDriver.Daemon");
        File.WriteAllText(apphost, "no version, no sibling");

        Assert.Equal("", DaemonVersion.Read(apphost));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_SingleFileElfBundle_ReadsEmbeddedDaemonAssemblyVersion(bool compress)
    {
        var sub = Path.Combine(_dir, compress ? "sf-compressed" : "sf-raw");
        Directory.CreateDirectory(sub);
        var bundle = Path.Combine(sub, "OpenTabletDriver.Daemon");
        WriteSyntheticSingleFileBundle(bundle, File.ReadAllBytes(_siblingDll), compress);

        Assert.Equal(_knownVersion, DaemonVersion.Read(bundle));
    }

    [Fact]
    public void DaemonProcessPath_ResolvesLinuxCmdlineDotnetDaemonTarget()
    {
        byte[] cmdline = Encoding.UTF8.GetBytes(
            "/usr/bin/dotnet\0--roll-forward\0Major\0/usr/lib/opentabletdriver/OpenTabletDriver.Daemon.dll\0");
        Assert.Equal("/usr/lib/opentabletdriver/OpenTabletDriver.Daemon.dll",
            DaemonProcessPath.ParseLinuxCmdlineDaemonArg(cmdline, "/tmp"));

        byte[] relativeCmdline = Encoding.UTF8.GetBytes("dotnet\0OpenTabletDriver.Daemon.dll\0");
        Assert.Equal(Path.GetFullPath(Path.Combine("/tmp", "OpenTabletDriver.Daemon.dll")),
            DaemonProcessPath.ParseLinuxCmdlineDaemonArg(relativeCmdline, "/tmp"));

        byte[] otherCmdline = Encoding.UTF8.GetBytes("/usr/bin/dotnet\0/usr/lib/other/App.dll\0");
        Assert.Null(DaemonProcessPath.ParseLinuxCmdlineDaemonArg(otherCmdline, "/tmp"));
    }

    private static void WriteSyntheticSingleFileBundle(string outputPath, byte[] dllBytes, bool compress)
    {
        byte[] bundleSignature =
        [
            0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38,
            0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
            0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18,
            0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae,
        ];

        using var fs = File.Create(outputPath);
        using var writer = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: true);

        // Simulated ELF host bytes (non-PE so FileVersionInfo returns empty).
        writer.Write(new byte[] { 0x7f, (byte)'E', (byte)'L', (byte)'F', 0, 0, 0, 0 });

        long payloadOffset = fs.Position;
        byte[] payload;
        long compressedSize = 0;
        if (compress)
        {
            using var ms = new MemoryStream();
            using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                ds.Write(dllBytes, 0, dllBytes.Length);
            payload = ms.ToArray();
            compressedSize = payload.Length;
        }
        else
        {
            payload = dllBytes;
        }
        writer.Write(payload);

        long headerOffset = fs.Position;
        writer.Write(6u); // MajorVersion
        writer.Write(0u); // MinorVersion
        writer.Write(1);  // FileCount
        writer.Write("TestBundleId");
        writer.Write(new byte[40]); // Deps/RuntimeConfig locations + Flags
        writer.Write(payloadOffset);
        writer.Write((long)dllBytes.Length);
        writer.Write(compressedSize);
        writer.Write((byte)1);
        writer.Write(DaemonVersion.SiblingAssemblyName);

        writer.Write(headerOffset);
        writer.Write(bundleSignature);
    }
}
