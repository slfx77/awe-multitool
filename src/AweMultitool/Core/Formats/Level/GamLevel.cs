namespace AweMultitool.Core.Formats.Level;

/// <summary>A parsed <c>.gam</c> file: every entity placed in one level.</summary>
public sealed class GamLevel
{
    public required string LevelId { get; init; }

    public required IReadOnlyList<GamObject> Objects { get; init; }

    /// <summary>Bytes consumed. Equal to the file length for a well-formed level.</summary>
    public int BytesConsumed { get; init; }
}