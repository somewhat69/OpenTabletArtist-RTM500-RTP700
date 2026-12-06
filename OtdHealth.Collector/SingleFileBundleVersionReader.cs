using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

namespace OtdHealth.Collector;

/// <summary>
/// Reads an embedded managed assembly's version directly out of a .NET SingleFile bundle without executing
/// the binary or relying on Win32 PE version resources (which Linux ELF and macOS Mach-O binaries lack).
/// </summary>
internal static class SingleFileBundleVersionReader
{
    // Exact 32-byte bundle signature from Microsoft.NET.HostModel.Bundle.Bundler.BundleHeaderPlaceholder.
    private static readonly byte[] BundleSignature =
    [
        0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38,
        0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
        0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18,
        0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae,
    ];

    private const int HeaderOffsetBytes = sizeof(long);
    private const int ChunkSize = 128 * 1024;
    private const long MaxAssemblyBytes = 64 * 1024 * 1024;

    internal static string TryReadAssemblyVersion(string executablePath, string assemblyFileName)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || string.IsNullOrWhiteSpace(assemblyFileName))
            return "";

        try
        {
            using var fs = new FileStream(
                executablePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            int minBundleLength = HeaderOffsetBytes + BundleSignature.Length;
            if (!fs.CanSeek || fs.Length < minBundleLength)
                return "";

            int overlap = minBundleLength;
            byte[] buffer = new byte[overlap + ChunkSize];
            int carry = 0;
            long windowFileOffset = 0;
            long nextReadOffset = 0;

            while (nextReadOffset < fs.Length)
            {
                fs.Position = nextReadOffset;
                int bytesRead = fs.Read(buffer, carry, ChunkSize);
                if (bytesRead <= 0) break;

                nextReadOffset += bytesRead;
                int total = carry + bytesRead;
                var span = buffer.AsSpan(0, total);
                int searchStart = HeaderOffsetBytes;

                while (searchStart <= total - BundleSignature.Length)
                {
                    int relIdx = span[searchStart..].IndexOf(BundleSignature);
                    if (relIdx < 0) break;

                    int absSigIdx = searchStart + relIdx;
                    long sigFileOffset = windowFileOffset + absSigIdx;
                    long headerOffset = BinaryPrimitives.ReadInt64LittleEndian(
                        span.Slice(absSigIdx - HeaderOffsetBytes, HeaderOffsetBytes));

                    if (headerOffset > sigFileOffset + BundleSignature.Length
                        && headerOffset < fs.Length
                        && TryReadAtHeader(fs, headerOffset, assemblyFileName, out string version))
                    {
                        return version;
                    }

                    searchStart = absSigIdx + 1;
                }

                int newCarry = Math.Min(overlap, total);
                Buffer.BlockCopy(buffer, total - newCarry, buffer, 0, newCarry);
                windowFileOffset = nextReadOffset - newCarry;
                carry = newCarry;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return "";
        }

        return "";
    }

    private static bool TryReadAtHeader(
        FileStream fs,
        long headerOffset,
        string assemblyFileName,
        out string version)
    {
        version = "";
        try
        {
            fs.Position = headerOffset;
            using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);

            if (fs.Length - headerOffset < sizeof(uint) * 2 + sizeof(int) + 1)
                return false;

            uint majorVersion = br.ReadUInt32();
            uint minorVersion = br.ReadUInt32();
            int fileCount = br.ReadInt32();

            if (majorVersion is < 1 or > 20 || minorVersion > 20 || fileCount is <= 0 or > 100_000)
                return false;

            if (ReadBoundedString(br, maxBytes: 512) is null)
                return false;

            if (majorVersion >= 2)
            {
                const int v2HeaderFieldsSize = sizeof(long) * 4 + sizeof(ulong);
                if (fs.Position + v2HeaderFieldsSize > fs.Length) return false;
                fs.Position += v2HeaderFieldsSize;
            }

            int minEntryBytes = (majorVersion >= 6 ? sizeof(long) * 3 : sizeof(long) * 2) + 2;
            for (int i = 0; i < fileCount; i++)
            {
                if (fs.Position + minEntryBytes > fs.Length) return false;

                long offset = br.ReadInt64();
                long size = br.ReadInt64();
                long compressedSize = majorVersion >= 6 ? br.ReadInt64() : 0;
                _ = br.ReadByte(); // FileType

                string? relativePath = ReadBoundedString(br, maxBytes: 2048);
                if (relativePath is null) return false;

                string entryName = Path.GetFileName(relativePath.Replace('\\', '/'));
                if (!string.Equals(entryName, assemblyFileName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (offset <= 0 || size is <= 0 or > MaxAssemblyBytes || compressedSize < 0)
                    return false;

                long payloadSize = compressedSize > 0 ? compressedSize : size;
                if (offset + payloadSize > fs.Length)
                    return false;

                byte[]? assemblyBytes = ExtractEntryBytes(fs, offset, size, compressedSize);
                return assemblyBytes is not null && TryReadPeAssemblyVersion(assemblyBytes, out version);
            }
        }
        catch (Exception ex) when (ex is EndOfStreamException
                                       or InvalidDataException
                                       or BadImageFormatException
                                       or IOException)
        {
            return false;
        }

        return false;
    }

    private static byte[]? ExtractEntryBytes(FileStream fs, long offset, long size, long compressedSize)
    {
        fs.Position = offset;
        if (compressedSize == 0)
        {
            byte[] raw = new byte[size];
            fs.ReadExactly(raw);
            return raw;
        }

        byte[] compressed = new byte[compressedSize];
        fs.ReadExactly(compressed);

        using var src = new MemoryStream(compressed, writable: false);
        using var deflate = new DeflateStream(src, CompressionMode.Decompress);
        byte[] output = new byte[size];
        int readTotal = 0;
        while (readTotal < output.Length)
        {
            int n = deflate.Read(output, readTotal, output.Length - readTotal);
            if (n == 0) break;
            readTotal += n;
        }
        return readTotal == output.Length ? output : null;
    }

    private static string? ReadBoundedString(BinaryReader br, int maxBytes)
    {
        int length = br.Read7BitEncodedInt();
        var stream = br.BaseStream;
        if (length < 0 || length > maxBytes || stream.Position + length > stream.Length)
            return null;

        byte[] bytes = br.ReadBytes(length);
        return bytes.Length == length ? Encoding.UTF8.GetString(bytes) : null;
    }

    private static bool TryReadPeAssemblyVersion(byte[] assemblyBytes, out string version)
    {
        version = "";
        using var ms = new MemoryStream(assemblyBytes, writable: false);
        using var pe = new PEReader(ms);
        if (!pe.HasMetadata) return false;

        var md = pe.GetMetadataReader();
        var assembly = md.GetAssemblyDefinition();

        string? informationalVersion = null;
        string? fileVersion = null;

        foreach (var handle in assembly.GetCustomAttributes())
        {
            var attribute = md.GetCustomAttribute(handle);
            if (GetAttributeTypeName(md, attribute) is not ("System.Reflection", var typeName))
                continue;

            if (typeName == "AssemblyInformationalVersionAttribute")
                informationalVersion ??= ReadAttributeString(md, attribute.Value);
            else if (typeName == "AssemblyFileVersionAttribute")
                fileVersion ??= ReadAttributeString(md, attribute.Value);
        }

        string raw = informationalVersion ?? fileVersion ?? assembly.Version.ToString();
        version = raw.Trim().Split('+')[0];
        return version.Length > 0;
    }

    private static (string Namespace, string Name)? GetAttributeTypeName(MetadataReader md, CustomAttribute attribute)
    {
        EntityHandle typeHandle = attribute.Constructor.Kind switch
        {
            HandleKind.MemberReference => md.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent,
            HandleKind.MethodDefinition => md.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor)
                .GetDeclaringType(),
            _ => default,
        };

        if (typeHandle.Kind == HandleKind.TypeReference)
        {
            var tr = md.GetTypeReference((TypeReferenceHandle)typeHandle);
            return (md.GetString(tr.Namespace), md.GetString(tr.Name));
        }

        if (typeHandle.Kind == HandleKind.TypeDefinition)
        {
            var td = md.GetTypeDefinition((TypeDefinitionHandle)typeHandle);
            return (md.GetString(td.Namespace), md.GetString(td.Name));
        }

        return null;
    }

    private static string? ReadAttributeString(MetadataReader md, BlobHandle handle)
    {
        if (handle.IsNil) return null;
        var blob = md.GetBlobReader(handle);
        if (blob.Length < 3 || blob.ReadUInt16() != 0x0001) return null;
        return blob.ReadSerializedString();
    }
}
