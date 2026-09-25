using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Discs;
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
    /// <summary>Recognizes supported image extensions and sector layout without scanning directories.</summary>
    /// <param name="path">The image or cue sheet to inspect.</param>
    /// <returns>Whether a readable track or supported image layout is available.</returns>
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

        return Iso9660Image.IsSupportedImage(path);
    }

    /// <summary>Enumerates every file in authored ISO9660 directory order.</summary>
    /// <param name="path">A cooked image, raw image or cue sheet.</param>
    /// <returns>File metadata with sector addresses and exact payload lengths.</returns>
    public static IReadOnlyList<ArchiveEntry> GetFileList(string path) => GetFileList(path, default);

    /// <summary>Enumerates metadata through bounded sector buffers with cancellation between records.</summary>
    /// <param name="path">A cooked image, raw image or cue sheet.</param>
    /// <param name="cancellationToken">Cancels source resolution and directory scanning.</param>
    /// <returns>File metadata that remains valid after the scan's source handle closes.</returns>
    /// <exception cref="InvalidDataException">The descriptor, directory or sector range is malformed.</exception>
    /// <exception cref="OperationCanceledException">The scan is canceled.</exception>
    public static IReadOnlyList<ArchiveEntry> GetFileList(string path, CancellationToken cancellationToken)
    {
        using var source = Open(path, cancellationToken);
        return source.Entries;
    }

    /// <summary>Owns one image and its catalog until the surrounding extraction has finished.</summary>
    /// <param name="path">The original image or cue path.</param>
    /// <param name="cancellationToken">Cancels before opening and throughout metadata parsing.</param>
    /// <returns>An owner whose entry streams borrow the same file handle.</returns>
    /// <exception cref="InvalidDataException">The image or a directory record is invalid.</exception>
    internal static DiscImageSource Open(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var image = Iso9660Image.Open(ResolveImagePath(path, cancellationToken), cancellationToken);
        try { return new DiscImageSource(image); }
        catch { image.Dispose(); throw; }
    }

    /// <summary>Extracts in directory order, publishing each complete file through the shared bounded writer.</summary>
    /// <param name="path">The original image or cue path.</param>
    /// <param name="outputDirectory">The destination root, using the existing archive name policy.</param>
    /// <param name="onProgress">Called after each commit with one-based progress and the catalog count.</param>
    /// <param name="cancellationToken">Cancels scanning, sector reads and staged publication.</param>
    /// <returns>The committed file count, including repeated output names and empty files.</returns>
    /// <exception cref="IOException">Input reading or output publication fails; earlier outputs remain.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is observed before the current file commits.</exception>
    public static int ExtractFiles(string path, string outputDirectory,
        Action<int, int>? onProgress = null, CancellationToken cancellationToken = default)
    {
        using var source = Open(path, cancellationToken);
        var written = 0;
        foreach (var entry in source.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var input = source.OpenEntry(entry, cancellationToken);
            var destination = ArchiveExtractionPath.Resolve(outputDirectory, entry.FullName);
            StagedStreamExport.WriteAsync(input, destination, entry.Size, overwrite: true,
                cancellationToken: cancellationToken).GetAwaiter().GetResult();
            written++;
            onProgress?.Invoke(written, source.Entries.Count);
        }
        return written;
    }

    /// <summary>Resolves a <c>.cue</c> to the binary track it references; other paths pass through.</summary>
    /// <param name="path">The original image or cue path.</param>
    /// <param name="cancellationToken">Cancellation while scanning cue lines.</param>
    /// <returns>The readable track path or the unchanged image path.</returns>
    /// <exception cref="FileNotFoundException">The cue has no readable named or same-stem track.</exception>
    internal static string ResolveImagePath(string path, CancellationToken cancellationToken = default)
    {
        return string.Equals(Path.GetExtension(path), ".cue", StringComparison.OrdinalIgnoreCase)
            ? ResolveTrackFile(path, cancellationToken)
              ?? throw new FileNotFoundException($"Cue sheet '{path}' references no readable track file.")
            : path;
    }

    /// <summary>Finds the first readable FILE reference, retaining the same-stem binary fallback.</summary>
    /// <param name="cuePath">The cue sheet read one line at a time.</param>
    /// <param name="cancellationToken">Cancellation between cue records.</param>
    /// <returns>A readable track path, or null if no supported reference resolves.</returns>
    private static string? ResolveTrackFile(string cuePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(cuePath) ?? ".";

        foreach (var line in File.ReadLines(cuePath))
        {
            cancellationToken.ThrowIfCancellationRequested();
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

}
