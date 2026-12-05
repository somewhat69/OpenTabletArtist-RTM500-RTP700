using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenTabletDriver.Configurations;
using OpenTabletDriver.Desktop.Reflection.Metadata;

namespace OtdHealth.Collector;

public static class FileProbes
{
    // File/Directory.Exists swallow access errors. Only actual absence counts as absent evidence.
    public static bool Exists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    public static PluginMetadata? ReadWindowsInk(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) throw new ProbeUnavailableException("The daemon plugin directory is unknown.");
        string path = Path.Combine(directory, "Windows Ink", "metadata.json");
        if (!Exists(path)) return null;
        return JsonConvert.DeserializeObject<PluginMetadata>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Windows Ink metadata is null.");
    }

    public static InkObservation WindowsInk(string directory, string expectedVersion)
    {
        var metadata = ReadWindowsInk(directory);
        if (metadata == null) return new(false, false);
        if (!Version.TryParse(expectedVersion, out var version))
            throw new ProbeUnavailableException("An expected OTD version is required to assess plugin compatibility.");
        return new(true, !metadata.IsSupportedBy(version));
    }

    public static IReadOnlySet<string> ConfigurationOverrides(string directory, bool tolerateInvalidFiles = false)
    {
        if (string.IsNullOrWhiteSpace(directory)) throw new ProbeUnavailableException("The daemon configuration directory is unknown.");
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Exists(directory)) return result;
        var names = new DeviceConfigurationProvider().TabletConfigurations.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (names.Count == 0) throw new InvalidDataException("The built-in configuration catalog is empty.");
        foreach (var path in Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories))
        {
            try
            {
                var name = (string?)JObject.Parse(File.ReadAllText(path))["Name"];
                if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException($"Configuration has no Name: {path}");
                if (names.Contains(name)) result.Add(name);
            }
            catch (Exception ex) when (tolerateInvalidFiles && ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
            { /* The legacy browse page can retain known overrides. Health collection uses strict mode. */ }
        }
        return result;
    }

    // Standard .NET single-file bundle trailer signature (Microsoft.NET.HostModel.Bundle).
    private static ReadOnlySpan<byte> SingleFileBundleSignature =>
    [
        0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38,
        0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
        0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18,
        0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae,
    ];

    public static string DaemonVersion(string executablePath, string siblingAssemblyName = "OpenTabletDriver.Daemon.dll")
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            throw new ProbeUnavailableException("The connected daemon executable is unknown.");

        var version = ReadFileVersionInfo(executablePath);
        if (version.Length > 0) return version;

        version = TryReadAssemblyVersionFromFile(executablePath);
        if (version.Length > 0) return version;

        if (Path.GetDirectoryName(executablePath) is { Length: > 0 } dir)
        {
            var sibling = Path.Combine(dir, siblingAssemblyName);
            if (Exists(sibling))
            {
                version = ReadFileVersionInfo(sibling);
                if (version.Length > 0) return version;

                version = TryReadAssemblyVersionFromFile(sibling);
                if (version.Length > 0) return version;
            }
        }

        version = TryReadSingleFileEntryVersion(executablePath, siblingAssemblyName);
        if (version.Length > 0) return version;

        throw new ProbeUnavailableException("No daemon version resource is available.");
    }

    private static string ReadFileVersionInfo(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return (info.ProductVersion ?? info.FileVersion ?? "").Trim().Split('+')[0];
    }

    private static string TryReadAssemblyVersionFromFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return ReadPeVersionFromStream(stream);
        }
        catch
        {
            return "";
        }
    }

    private static string TryReadSingleFileEntryVersion(string bundlePath, string entryFileName)
    {
        try
        {
            using var stream = File.OpenRead(bundlePath);
            if (!TryLocateSingleFileEntry(stream, entryFileName, out var location)) return "";

            stream.Position = location.Offset;
            int readSize = checked((int)(location.CompressedSize > 0 ? location.CompressedSize : location.Size));
            byte[] raw = new byte[readSize];
            stream.ReadExactly(raw);

            if (location.CompressedSize > 0)
            {
                using var compressed = new MemoryStream(raw, writable: false);
                using var deflate = new DeflateStream(compressed, CompressionMode.Decompress);
                byte[] uncompressed = new byte[checked((int)location.Size)];
                deflate.ReadExactly(uncompressed);
                using var peStream = new MemoryStream(uncompressed, writable: false);
                return ReadPeVersionFromStream(peStream);
            }

            using var rawStream = new MemoryStream(raw, writable: false);
            return ReadPeVersionFromStream(rawStream);
        }
        catch
        {
            return "";
        }
    }

    private static bool TryLocateSingleFileEntry(
        Stream stream,
        string entryFileName,
        out (long Offset, long Size, long CompressedSize) location)
    {
        location = default;
        if (stream.Length < 40) return false;

        const int prefixAndSig = 8 + 32;
        byte[] buffer = new byte[64 * 1024];
        int carry = 0;

        while (true)
        {
            int read = stream.ReadAtLeast(buffer.AsSpan(carry), buffer.Length - carry, throwOnEndOfStream: false);
            int total = carry + read;
            if (total < prefixAndSig) return false;

            int searchPos = 8;
            while (searchPos <= total - 32)
            {
                int found = buffer.AsSpan(searchPos, total - searchPos).IndexOf(SingleFileBundleSignature);
                if (found < 0) break;

                int sigIdx = searchPos + found;
                long headerOffset = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(sigIdx - 8, 8));
                long resumeStreamPos = stream.Position;

                if (headerOffset > 0
                    && headerOffset < stream.Length - 12
                    && TryScanBundleManifest(stream, headerOffset, entryFileName, out location))
                {
                    return true;
                }

                stream.Position = resumeStreamPos;
                searchPos = sigIdx + 1;
            }

            if (read == 0) return false;

            Buffer.BlockCopy(buffer, total - prefixAndSig, buffer, 0, prefixAndSig);
            carry = prefixAndSig;
        }
    }

    private static bool TryScanBundleManifest(
        Stream stream,
        long headerOffset,
        string entryFileName,
        out (long Offset, long Size, long CompressedSize) location)
    {
        location = default;
        const long maxEntryBytes = 64L * 1024 * 1024;
        try
        {
            stream.Position = headerOffset;
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            uint majorVersion = reader.ReadUInt32();
            _ = reader.ReadUInt32(); // minorVersion
            int fileCount = reader.ReadInt32();
            if (majorVersion is < 1 or > 20 || fileCount is <= 0 or > 100_000) return false;

            _ = reader.ReadString(); // bundleId
            if (majorVersion >= 2) stream.Seek(40, SeekOrigin.Current);

            for (int i = 0; i < fileCount; i++)
            {
                long offset = reader.ReadInt64();
                long size = reader.ReadInt64();
                long compressedSize = majorVersion >= 6 ? reader.ReadInt64() : 0;
                _ = reader.ReadByte(); // fileType
                string relativePath = reader.ReadString();

                int sep = relativePath.LastIndexOfAny(['/', '\\']);
                string fileName = sep >= 0 ? relativePath[(sep + 1)..] : relativePath;
                if (!string.Equals(fileName, entryFileName, StringComparison.OrdinalIgnoreCase)) continue;

                long payloadSize = compressedSize > 0 ? compressedSize : size;
                if (offset <= 0 || size <= 0 || size > maxEntryBytes
                    || compressedSize < 0 || compressedSize > maxEntryBytes || offset + payloadSize > stream.Length)
                    return false;

                location = (offset, size, compressedSize);
                return true;
            }
        }
        catch
        {
            return false;
        }
        return false;
    }

    private static string ReadPeVersionFromStream(Stream peStream)
    {
        using var pe = new PEReader(peStream, PEStreamOptions.LeaveOpen);
        if (!pe.HasMetadata) return "";

        var md = pe.GetMetadataReader();
        string informationalVersion = "";
        string fileVersion = "";

        foreach (var handle in md.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attr = md.GetCustomAttribute(handle);
            string typeName = GetAttributeTypeName(md, attr.Constructor);
            if (typeName == "AssemblyInformationalVersionAttribute")
                informationalVersion = ReadAttributeString(md, attr.Value);
            else if (typeName == "AssemblyFileVersionAttribute")
                fileVersion = ReadAttributeString(md, attr.Value);
        }

        if (informationalVersion.Length > 0) return informationalVersion;
        if (fileVersion.Length > 0) return fileVersion;
        return md.GetAssemblyDefinition().Version.ToString();
    }

    private static string GetAttributeTypeName(MetadataReader md, EntityHandle constructor)
    {
        if (constructor.Kind == HandleKind.MemberReference)
        {
            var parent = md.GetMemberReference((MemberReferenceHandle)constructor).Parent;
            if (parent.Kind == HandleKind.TypeReference)
                return md.GetString(md.GetTypeReference((TypeReferenceHandle)parent).Name);
            if (parent.Kind == HandleKind.TypeDefinition)
                return md.GetString(md.GetTypeDefinition((TypeDefinitionHandle)parent).Name);
        }
        else if (constructor.Kind == HandleKind.MethodDefinition)
        {
            var parent = md.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType();
            if (!parent.IsNil)
                return md.GetString(md.GetTypeDefinition(parent).Name);
        }
        return "";
    }

    private static string ReadAttributeString(MetadataReader md, BlobHandle value)
    {
        if (value.IsNil) return "";
        var blob = md.GetBlobReader(value);
        if (blob.Length < 4 || blob.ReadUInt16() != 0x0001) return "";
        return (blob.ReadSerializedString() ?? "").Trim().Split('+')[0];
    }
}
