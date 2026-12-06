using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using OpenTabletArtist.Domain;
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
    public void Read_SingleFileNativeBundle_ReturnsEmbeddedDaemonAssemblyVersion(bool compress)
    {
        var bundleDir = Path.Combine(_dir, compress ? "single-compressed" : "single-raw");
        Directory.CreateDirectory(bundleDir);
        var bundlePath = Path.Combine(bundleDir, "OpenTabletDriver.Daemon");

        byte[] dllBytes = File.ReadAllBytes(_siblingDll);
        byte[] payload;
        if (compress)
        {
            using var ms = new MemoryStream();
            using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                deflate.Write(dllBytes);
            payload = ms.ToArray();
        }
        else
        {
            payload = dllBytes;
        }

        byte[] signature =
        [
            0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38,
            0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
            0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18,
            0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae,
        ];
        using (var fs = File.Create(bundlePath))
        using (var bw = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: true))
        {
            // Native ELF/Mach-O stub carrying an unpatched placeholder first to ensure false hits are skipped,
            // followed by the real AppHost slot that points past the embedded payload to the manifest header.
            bw.Write(Encoding.ASCII.GetBytes("ELF_STUB"));
            bw.Write(0L);
            bw.Write(signature);

            long headerSlotPos = fs.Position;
            bw.Write(0L);
            bw.Write(signature);

            long payloadOffset = fs.Position;
            bw.Write(payload);

            long headerOffset = fs.Position;
            bw.Write(6u); // MajorVersion
            bw.Write(0u); // MinorVersion
            bw.Write(1);  // FileCount
            bw.Write("FakeBundleId");
            bw.Write(0L); // DepsJsonOffset
            bw.Write(0L); // DepsJsonSize
            bw.Write(0L); // RuntimeConfigOffset
            bw.Write(0L); // RuntimeConfigSize
            bw.Write(0UL); // Flags

            bw.Write(payloadOffset);
            bw.Write((long)dllBytes.Length);
            bw.Write(compress ? (long)payload.Length : 0L);
            bw.Write((byte)1); // FileType.Assembly
            bw.Write(DaemonVersion.SiblingAssemblyName);

            fs.Position = headerSlotPos;
            bw.Write(headerOffset);
        }

        Assert.Equal(_knownVersion, DaemonVersion.Read(bundlePath));
    }
}
