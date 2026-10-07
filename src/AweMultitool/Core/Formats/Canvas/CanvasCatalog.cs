using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>
///     Indexes every image in an installed game: the <c>Canv</c> chunks of its containers, the loose
///     files beside them, and — on demand — what is still readable in container free space.
/// </summary>
public static class CanvasCatalog
{
    /// <summary>
    ///     Lists every container holding canvases, plus the loose files, without decoding any pixels.
    /// </summary>
    public static IReadOnlyList<CanvasSource> Scan(
        string openedRoot, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = GameTextureLibrary.FindInstalledRoot(openedRoot, cancellationToken);
        var sources = new List<CanvasSource>();

        // Recurse the whole install rather than omt/ alone: alpha.omt — the game's bitmap font —
        // sits in the payload root, and a narrower sweep silently drops all 131 of its glyphs.
        foreach (var file in Directory.EnumerateFiles(root, "*.omt", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<CanvasRef> live;
            try
            {
                using var source = File.OpenRead(file);
                live = ReadLive(file, source, cancellationToken);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                continue;
            }

            if (live.Count > 0)
            {
                sources.Add(new CanvasSource
                {
                    Path = file,
                    DisplayName = Path.GetFileName(file),
                    IsLooseFiles = false,
                    Live = live
                });
            }
        }

        // By name, matching the Levels and Models lists: a browser is something you look things up
        // in, and the biggest container is only interesting once.
        sources.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));

        // Appended after the sort so the loose-file pseudo-container stays last, where it reads as
        // the "everything else" bucket rather than sorting into the middle under L.
        var loose = ReadLoose(root, cancellationToken);
        if (loose.Count > 0)
        {
            sources.Add(new CanvasSource
            {
                Path = "",
                DisplayName = "Loose files",
                IsLooseFiles = true,
                Live = loose
            });
        }

        cancellationToken.ThrowIfCancellationRequested();
        return sources;
    }

    /// <summary>Lists named canvas chunks and their header facts without decoding pixels.</summary>
    public static IReadOnlyList<CanvasRef> ReadLive(string omtPath, ReadOnlySpan<byte> data) =>
        ReadLive(omtPath, new BorrowedBinaryReader(data));

    /// <summary>Indexes canvas headers through one borrowed container without loading unrelated payloads.</summary>
    /// <param name="omtPath">The original path retained in each occurrence identity.</param>
    /// <param name="stream">The readable, seekable container at its current position; it remains open and its position is restored.</param>
    /// <param name="cancellationToken">Cancels directory and per-canvas metadata reads.</param>
    /// <returns>The same ordered names, identifiers, offsets and nullable header facts as the span overload.</returns>
    public static IReadOnlyList<CanvasRef> ReadLive(string omtPath, Stream stream,
        CancellationToken cancellationToken = default)
    {
        var reader = new BorrowedBinaryReader(stream, cancellationToken);
        var incomingPosition = stream.Position;
        try { return ReadLive(omtPath, reader); }
        finally { stream.Position = incomingPosition; }
    }

    /// <summary>Projects directory occurrences from bounded metadata while leaving pixel bodies in their source.</summary>
    /// <param name="omtPath">The source path used by each canvas reference.</param>
    /// <param name="reader">The borrowed complete container.</param>
    /// <returns>Live canvas references in directory order, including malformed headers with null metadata.</returns>
    private static List<CanvasRef> ReadLive(string omtPath, BorrowedBinaryReader reader)
    {
        var found = new List<CanvasRef>();
        foreach (var entry in OmtFile.ReadCore(reader).Entries)
        {
            reader.CheckCancellation();
            if (entry.Directory != OmtFile.CanvasType) continue;
            var payload = reader.Slice(entry.Offset, entry.Size);
            found.Add(new CanvasRef
            {
                Origin = CanvasOrigin.LiveChunk,
                SourcePath = omtPath,
                Name = entry.Name,
                ChunkId = entry.Id,
                Offset = (int)entry.Offset,
                Length = (int)entry.Size,
                Info = OmCvDecoder.TryReadInfo(payload, out var info) ? info : null
            });
        }
        reader.CheckCancellation();
        return found;
    }

    /// <summary>Carves a container's unreferenced ranges and keeps successfully decoded canvases.</summary>
    /// <remarks>Call on demand for an opened container; carving validates the mixed-asset recovery boundaries.</remarks>
    public static IReadOnlyList<CanvasRef> Recover(string omtPath, ReadOnlySpan<byte> data) =>
        Recover(omtPath, new BorrowedBinaryReader(data));

    /// <summary>Recovers canvas metadata through bounded reads without buffering the container.</summary>
    /// <param name="omtPath">The original path retained in recovered occurrence identities.</param>
    /// <param name="stream">The borrowed readable, seekable container; the incoming position is restored and ownership remains with the caller.</param>
    /// <param name="cancellationToken">Cancels scanning, candidate decoding and duplicate detection.</param>
    /// <returns>Recovered references with the same order, names, header facts and duplicate flags as the span overload.</returns>
    public static IReadOnlyList<CanvasRef> Recover(string omtPath, Stream stream,
        CancellationToken cancellationToken = default)
    {
        var reader = new BorrowedBinaryReader(stream, cancellationToken);
        var incomingPosition = stream.Position;
        try { return Recover(omtPath, reader); }
        finally { stream.Position = incomingPosition; }
    }

    /// <summary>Projects the common mixed-asset recovery results without retaining source bytes.</summary>
    /// <param name="omtPath">The original source path.</param>
    /// <param name="reader">The bounded borrowed container.</param>
    /// <returns>Canvas references retaining recovery occurrence identity and duplicate status.</returns>
    private static List<CanvasRef> Recover(string omtPath, BorrowedBinaryReader reader)
    {
        var found = new List<CanvasRef>();
        foreach (var asset in OmtCarver.Carve(reader))
        {
            reader.CheckCancellation();
            if (asset.Kind != CarvedKind.Canvas) continue;
            var payload = reader.Slice(asset.Offset, asset.Length);
            found.Add(new CanvasRef
            {
                Origin = CanvasOrigin.Recovered,
                SourcePath = omtPath,
                Name = asset.SuggestedName,
                Offset = asset.Offset,
                Length = asset.Length,
                IsDuplicateOfLiveChunk = asset.IsDuplicate,
                Info = OmCvDecoder.TryReadInfo(payload, out var info) ? info : null
            });
        }
        reader.CheckCancellation();
        return found;
    }

    /// <summary>Collects and sorts recognized loose images without decoding their pixels.</summary>
    private static List<CanvasRef> ReadLoose(string root, CancellationToken cancellationToken)
    {
        var found = new List<CanvasRef>();

        foreach (var file in LooseImageIndex.EnumerateSupportedImages(root, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            found.Add(DescribeLoose(root, file));
        }

        found.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return found;
    }

    /// <summary>Describes a loose image while retaining its source-relative name and nullable header facts.</summary>
    private static CanvasRef DescribeLoose(string root, string file)
    {
        var length = 0;
        try
        {
            length = (int)new FileInfo(file).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file that will not stat still belongs in the listing; it just has no size.
        }

        var directory = Path.GetDirectoryName(file);
        var relative = directory is null
            ? ""
            : Path.GetRelativePath(root, directory);

        return new CanvasRef
        {
            Origin = CanvasOrigin.LooseFile,
            SourcePath = file,
            Name = Path.GetFileNameWithoutExtension(file),
            RelativeDirectory = relative is "." ? "" : relative,
            Length = length,

            // Header only, so this stays a listing rather than a decode. A file that will not
            // identify still belongs in the listing; it just has no facts.
            Info = LooseImageFile.Identify(file)
        };
    }
}
