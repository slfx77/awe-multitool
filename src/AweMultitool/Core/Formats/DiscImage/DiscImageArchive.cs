using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Formats.DiscImage;

/// <summary>
///     Reads the ISO9660 filesystem out of a CD image, handling both plain 2048-byte-per-sector
///     <c>.iso</c> files and raw 2352-byte-per-sector <c>.bin</c> dumps.
/// </summary>
/// <remarks>
///     Raw sectors carry a 12-byte sync pattern and 4-byte header before the user data and 288 bytes of
///     error correction after it, so Mode 1 payload starts at +16 and Mode 2 at +24. The retail
///     <c>Jimmy Neutron: Boy Genius</c> disc is a single MODE1/2352 track.
/// </remarks>
public static class DiscImageArchive
{
    private const int RawSectorSize = 2352;
    private const int UserDataSize = 2048;
    private const int PvdLba = 16;
    private const int MaxDirectoryDepth = 32;

    private static ReadOnlySpan<byte> SyncPattern =>
        [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];

    public static bool IsDiscImage(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        var extension = Path.GetExtension(path);
        if (string.Equals(extension, ".cue", StringComparison.OrdinalIgnoreCase))
        {
            return ResolveTrackFile(path) is not null;
        }

        if (extension is not (".iso" or ".bin" or ".img") &&
            !string.Equals(extension, ".ISO", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            using var stream = File.OpenRead(path);
            return DetectSectorSize(stream) > 0;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Enumerates every file in the ISO9660 tree.</summary>
    public static IReadOnlyList<ArchiveEntry> GetFileList(string path)
    {
        var imagePath = ResolveImagePath(path);
        using var stream = File.OpenRead(imagePath);
        var sectorSize = DetectSectorSize(stream);
        if (sectorSize == 0)
        {
            throw new InvalidDataException($"'{path}' is not a recognised CD image.");
        }

        var reader = new SectorReader(stream, sectorSize);
        var pvd = reader.Read(PvdLba);

        if (Encoding.ASCII.GetString(pvd, 1, 5) != "CD001" || pvd[0] != 1)
        {
            throw new InvalidDataException(
                $"'{path}' has no ISO9660 primary volume descriptor at sector {PvdLba}.");
        }

        var rootExtent = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 2));
        var rootLength = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 10));

        var entries = new List<ArchiveEntry>();
        Walk(reader, (int)rootExtent, (int)rootLength, "", entries, 0);
        return entries;
    }

    /// <summary>Extracts every file in the image, preserving the on-disc directory tree.</summary>
    public static int ExtractFiles(
        string path, string outputDirectory,
        Action<int, int>? onProgress = null, CancellationToken cancellationToken = default)
    {
        var imagePath = ResolveImagePath(path);
        var entries = GetFileList(path);

        using var stream = File.OpenRead(imagePath);
        var reader = new SectorReader(stream, DetectSectorSize(stream));
        var written = 0;

        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var destination = ArchiveExtractionPath.Resolve(outputDirectory, entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

            using (var output = File.Create(destination))
            {
                var remaining = entry.Size;
                var lba = (int)entry.Offset;
                while (remaining > 0)
                {
                    var sector = reader.Read(lba++);
                    var take = (int)Math.Min(UserDataSize, remaining);
                    output.Write(sector, 0, take);
                    remaining -= take;
                }
            }

            written++;
            onProgress?.Invoke(written, entries.Count);
        }

        return written;
    }

    /// <summary>Resolves a <c>.cue</c> to the binary track it references; other paths pass through.</summary>
    internal static string ResolveImagePath(string path)
    {
        return string.Equals(Path.GetExtension(path), ".cue", StringComparison.OrdinalIgnoreCase)
            ? ResolveTrackFile(path)
              ?? throw new FileNotFoundException($"Cue sheet '{path}' references no readable track file.")
            : path;
    }

    private static string? ResolveTrackFile(string cuePath)
    {
        var directory = Path.GetDirectoryName(cuePath) ?? ".";

        foreach (var line in File.ReadLines(cuePath))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("FILE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var first = trimmed.IndexOf('"');
            var last = trimmed.LastIndexOf('"');
            var name = first >= 0 && last > first
                ? trimmed[(first + 1)..last]
                : trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1);

            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        // Some cue sheets name a track file that was renamed; fall back to a same-stem sibling.
        var sibling = Path.Combine(directory, Path.GetFileNameWithoutExtension(cuePath) + ".bin");
        return File.Exists(sibling) ? sibling : null;
    }

    /// <summary>Returns 2048 for a cooked image, 2352 for a raw one, or 0 when neither fits.</summary>
    private static int DetectSectorSize(FileStream stream)
    {
        Span<byte> probe = stackalloc byte[12];
        stream.Position = 0;
        if (stream.ReadAtLeast(probe, 12, false) == 12 &&
            probe.SequenceEqual(SyncPattern) &&
            stream.Length % RawSectorSize == 0)
        {
            return RawSectorSize;
        }

        return stream.Length % UserDataSize == 0 ? UserDataSize : 0;
    }

    private static void Walk(
        SectorReader reader, int extent, int length, string path, List<ArchiveEntry> entries, int depth)
    {
        if (depth > MaxDirectoryDepth)
        {
            throw new InvalidDataException(
                $"ISO9660 directory tree exceeds {MaxDirectoryDepth} levels at '{path}'; refusing to recurse further.");
        }

        var sectorCount = (length + UserDataSize - 1) / UserDataSize;
        var data = new byte[sectorCount * UserDataSize];
        for (var i = 0; i < sectorCount; i++)
        {
            reader.Read(extent + i).CopyTo(data, i * UserDataSize);
        }

        var position = 0;
        while (position < data.Length)
        {
            int recordLength = data[position];
            if (recordLength == 0)
            {
                // Directory records never straddle a sector boundary; a zero length means padding.
                position = (position / UserDataSize + 1) * UserDataSize;
                continue;
            }

            if (position + recordLength > data.Length)
            {
                break;
            }

            var childExtent = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(position + 2));
            var childLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(position + 10));
            var flags = data[position + 25];
            int nameLength = data[position + 32];
            var isDirectory = (flags & 0x02) != 0;

            // Entries 0 and 1 are the "." and ".." self-references.
            if (nameLength == 1 && data[position + 33] is 0 or 1)
            {
                position += recordLength;
                continue;
            }

            var rawName = Encoding.ASCII.GetString(data, position + 33, nameLength);
            var name = rawName.Split(';')[0].TrimEnd('.');
            var full = string.IsNullOrEmpty(path) ? name : $"{path}/{name}";

            if (isDirectory)
            {
                Walk(reader, childExtent, childLength, full, entries, depth + 1);
            }
            else
            {
                entries.Add(new ArchiveEntry
                {
                    Name = name,
                    Directory = path,
                    Size = childLength,
                    Offset = childExtent // an LBA, not a byte offset
                });
            }

            position += recordLength;
        }
    }

    /// <summary>Presents either sector layout as a stream of 2048-byte user-data blocks.</summary>
    private sealed class SectorReader(FileStream stream, int sectorSize)
    {
        private readonly byte[] _buffer = new byte[sectorSize];
        private readonly byte[] _userData = new byte[UserDataSize];

        public byte[] Read(int lba)
        {
            var position = (long)lba * sectorSize;
            if (position < 0 || position + sectorSize > stream.Length)
            {
                throw new InvalidDataException(
                    $"Sector {lba} lies outside the {stream.Length:N0}-byte image.");
            }

            stream.Position = position;
            stream.ReadExactly(_buffer);

            if (sectorSize == UserDataSize)
            {
                return _buffer;
            }

            // Mode 2 carries an 8-byte subheader after the 16-byte sync+header.
            var mode = _buffer[15];
            var payloadOffset = mode == 2 ? 24 : 16;
            Array.Copy(_buffer, payloadOffset, _userData, 0, UserDataSize);
            return _userData;
        }
    }
}