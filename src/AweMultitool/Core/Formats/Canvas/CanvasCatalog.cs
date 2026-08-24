using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Omt;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Where a canvas came from, which decides how its bytes are obtained.</summary>
public enum CanvasOrigin
{
    /// <summary>A <c>Canv</c> chunk the container's directory still lists.</summary>
    LiveChunk,

    /// <summary>Carved out of a container's free space; see <see cref="OmtCarver"/>.</summary>
    Recovered,

    /// <summary>A standalone image file shipped beside the containers.</summary>
    LooseFile,
}

/// <summary>
/// One addressable image, whatever produced it. Carries no pixels — decoding is the caller's choice.
/// </summary>
public sealed record CanvasRef
{
    public required CanvasOrigin Origin { get; init; }

    /// <summary>The <c>.omt</c> container, or the image file itself for <see cref="CanvasOrigin.LooseFile"/>.</summary>
    public required string SourcePath { get; init; }

    public required string Name { get; init; }

    /// <summary>OMT chunk id, or -1 for anything not listed in a directory.</summary>
    public int ChunkId { get; init; } = -1;

    public int Offset { get; init; }

    public int Length { get; init; }

    /// <summary>Recovered only: these bytes also exist as a live chunk in the same container.</summary>
    public bool IsDuplicateOfLiveChunk { get; init; }

    /// <summary>Header facts, read without unpacking. Null when the header will not parse.</summary>
    public CanvasInfo? Info { get; init; }

    /// <summary>
    /// Stable identity for caching. Names are unique neither across containers nor within one, so a
    /// name alone would collide.
    /// </summary>
    public string Key => $"{SourcePath}|{(int)Origin}|{ChunkId}|{Offset}|{Name}";
}

/// <summary>One node in a browser's source list: a container, or the loose-file group.</summary>
public sealed record CanvasSource
{
    /// <summary>The container's path; empty for the loose-file group.</summary>
    public required string Path { get; init; }

    public required string DisplayName { get; init; }

    public required bool IsLooseFiles { get; init; }

    /// <summary>Canvases the directory lists, or the loose files. Never includes recovered ones.</summary>
    public required IReadOnlyList<CanvasRef> Live { get; init; }
}

/// <summary>
/// Indexes every image in an installed game: the <c>Canv</c> chunks of its containers, the loose
/// files beside them, and — on demand — what is still readable in container free space.
/// </summary>
public static class CanvasCatalog
{
    /// <summary>
    /// Lists every container holding canvases, plus the loose files, without decoding any pixels.
    /// </summary>
    /// <remarks>
    /// Header facts are filled in during this pass, while each container's bytes are already in hand.
    /// A canvas header is ~30 bytes, so probing all 1614 costs nothing next to the read that was
    /// happening anyway — and it is what lets a browser show dimensions and depth without decoding.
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
                var data = File.ReadAllBytes(file);
                if (!OmtFile.IsOmt(data))
                {
                    continue;
                }

                live = ReadLive(file, data);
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
                    DisplayName = System.IO.Path.GetFileName(file),
                    IsLooseFiles = false,
                    Live = live,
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
                Live = loose,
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
                Info = OmCvDecoder.TryReadInfo(payload, out var info) ? info : null,
            });
        }

        return found;
    }

    /// <summary>
    /// Carves a container's free space and keeps what decoded as a canvas.
    /// </summary>
    /// <remarks>
    /// Expensive relative to reading a directory — the carver byte-walks every unreferenced range —
    /// so call this per container when one is opened, never across the whole install during a scan.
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
                Info = OmCvDecoder.TryReadInfo(payload, out var info) ? info : null,
            });
        }

        return found;
    }

    /// <summary>Decodes a container-backed canvas from bytes the caller already holds.</summary>
    public static CanvasImage Decode(CanvasRef item, ReadOnlySpan<byte> containerBytes)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (item.Origin == CanvasOrigin.LooseFile)
        {
            return DecodeLoose(item.SourcePath);
        }

        return OmCvDecoder.Decode(containerBytes.Slice(item.Offset, item.Length), item.Name);
    }

    /// <summary>
    /// Decodes a loose image to RGBA.
    /// </summary>
    /// <remarks>
    /// The format is sniffed rather than taken from the extension: <c>png/yokspy.png</c> is a Windows
    /// bitmap under a <c>.png</c> name.
    /// </remarks>
    public static CanvasImage DecodeLoose(string path)
    {
        using var image = Image.Load<Rgba32>(path);
        var rgba = new byte[image.Width * image.Height * 4];
        image.CopyPixelDataTo(rgba);
        return new CanvasImage(image.Width, image.Height, 32, rgba);
    }

    private static List<CanvasRef> ReadLoose(string root, CancellationToken cancellationToken)
    {
        var found = new List<CanvasRef>();

        // The same two directories GameTextureLibrary indexes: png/ holds the textures, and the
        // install root holds fontsmall.png and green_font.png.
        foreach (var directory in new[] { System.IO.Path.Combine(root, "png"), root })
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*.png"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                found.Add(DescribeLoose(file));
            }
        }

        found.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return found;
    }

    private static CanvasRef DescribeLoose(string file)
    {
        CanvasInfo? info = null;
        var length = 0;

        try
        {
            length = (int)new FileInfo(file).Length;

            // Identify reads the header only, so this stays a listing rather than a decode.
            var identified = Image.Identify(file);
            info = new CanvasInfo(
                identified.Width, identified.Height, identified.PixelType.BitsPerPixel,
                RowBytes: 0, Version: 0, PackUnitSize: 0, HasTransparency: false,
                PaletteKind: "none", PaletteEntries: 0);
        }
        catch (Exception ex) when (ex is UnknownImageFormatException or InvalidImageContentException
                                      or IOException)
        {
            // A file that will not identify still belongs in the listing; it just has no facts.
        }

        return new CanvasRef
        {
            Origin = CanvasOrigin.LooseFile,
            SourcePath = file,
            Name = System.IO.Path.GetFileNameWithoutExtension(file),
            Length = length,
            Info = info,
        };
    }
}
