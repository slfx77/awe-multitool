using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Omt;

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
    /// <remarks>
    ///     Header facts are filled in during this pass, while each container's bytes are already in hand.
    ///     A canvas header is ~30 bytes, so probing all 1614 costs nothing next to the read that was
    ///     happening anyway — and it is what lets a browser show dimensions and depth without decoding.
    /// </remarks>
    public static IReadOnlyList<CanvasSource> Scan(
        string openedRoot, CancellationToken cancellationToken = default)
    {
        var root = GameTextureLibrary.FindInstalledRoot(openedRoot);
        var sources = new List<CanvasSource>();

        // Recurse the whole install rather than omt/ alone: alpha.omt — the game's bitmap font —
        // sits in the payload root, and a narrower sweep silently drops all 131 of its glyphs.
        foreach (var file in Directory.EnumerateFiles(root, "*.omt", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<CanvasRef> live;
            try
            {
                // Sniff the eight-byte signature before committing to the payload. The sweep walks the
                // whole install, so a non-OMT file that happens to carry the extension used to be read
                // in full only to be discarded; OmtFile already offers a path overload that reads the
                // header alone, so this is reuse rather than a new primitive.
                if (!OmtFile.IsOmt(file))
                {
                    continue;
                }

                live = ReadLive(file, File.ReadAllBytes(file));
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

        return sources;
    }

    /// <summary>Lists the <c>Canv</c> chunks a container's directory names.</summary>
    public static IReadOnlyList<CanvasRef> ReadLive(string omtPath, ReadOnlySpan<byte> data)
    {
        var found = new List<CanvasRef>();

        foreach (var entry in OmtFile.GetFileList(data))
        {
            if (entry.Directory != OmtFile.CanvasType)
            {
                continue;
            }

            var payload = data.Slice((int)entry.Offset, (int)entry.Size);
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

        return found;
    }

    /// <summary>
    ///     Carves a container's free space and keeps what decoded as a canvas.
    /// </summary>
    /// <remarks>
    ///     Expensive relative to reading a directory — the carver byte-walks every unreferenced range —
    ///     so call this per container when one is opened, never across the whole install during a scan.
    /// </remarks>
    public static IReadOnlyList<CanvasRef> Recover(string omtPath, ReadOnlySpan<byte> data)
    {
        var found = new List<CanvasRef>();

        foreach (var asset in OmtCarver.Carve(data))
        {
            if (asset.Kind != CarvedKind.Canvas)
            {
                continue;
            }

            var payload = data.Slice(asset.Offset, asset.Length);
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

        return found;
    }

    private static List<CanvasRef> ReadLoose(string root, CancellationToken cancellationToken)
    {
        var found = new List<CanvasRef>();

        foreach (var file in LooseImageIndex.Enumerate(root, cancellationToken))
        {
            found.Add(DescribeLoose(root, file));
        }

        found.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return found;
    }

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