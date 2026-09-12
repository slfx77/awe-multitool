namespace AweMultitool.Core.Formats.Canvas;

/// <summary>
///     One addressable image, whatever produced it. Carries no pixels — decoding is the caller's choice.
/// </summary>
public sealed record CanvasRef
{
    public required CanvasOrigin Origin { get; init; }

    /// <summary>The <c>.omt</c> container, or the image file itself for <see cref="CanvasOrigin.LooseFile" />.</summary>
    public required string SourcePath { get; init; }

    public required string Name { get; init; }

    /// <summary>OMT chunk id, or -1 for anything not listed in a directory.</summary>
    public int ChunkId { get; init; } = -1;

    public int Offset { get; init; }

    public int Length { get; init; }

    /// <summary>Recovered only: these bytes also exist as a live chunk in the same container.</summary>
    public bool IsDuplicateOfLiveChunk { get; init; }

    /// <summary>
    ///     Loose only: the file's directory relative to the install root, or empty at the root.
    /// </summary>
    /// <remarks>
    ///     <see cref="Name" /> is the bare stem, which is unique in the first two generations but not in
    ///     the later ones — a generation-3 tree holds the same stem under many directories, and an
    ///     export that flattened them would silently overwrite.
    /// </remarks>
    public string RelativeDirectory { get; init; } = "";

    /// <summary>Header facts, read without unpacking. Null when the header will not parse.</summary>
    public CanvasInfo? Info { get; init; }

    /// <summary>
    ///     Stable identity for caching. Names are unique neither across containers nor within one, so a
    ///     name alone would collide.
    /// </summary>
    public string Key => $"{SourcePath}|{(int)Origin}|{ChunkId}|{Offset}|{Name}";
}