namespace AweMultitool.Core.Formats.Archives;

/// <summary>One recovered payload, validated by the decoder for its kind.</summary>
public sealed record CarvedAsset
{
    public required CarvedKind Kind { get; init; }

    public required CarvedOrigin Origin { get; init; }

    /// <summary>Absolute offset within the container.</summary>
    public required int Offset { get; init; }

    /// <summary>Length as reported by the payload's own decoder.</summary>
    public required int Length { get; init; }

    /// <summary>Human-readable summary — geometry for a canvas, format and duration for a wave.</summary>
    public required string Description { get; init; }

    /// <summary>
    ///     True when the payload decodes perfectly but carries no signal — a wave of pure silence.
    /// </summary>
    /// <remarks>
    ///     The authoring tool leaves behind runs of identical empty buffers, which are structurally valid
    ///     and completely uninteresting. They are reported separately so a recovery run is not buried in
    ///     them, but they are not hidden outright: a silent buffer where a sound is expected is itself a
    ///     finding.
    /// </remarks>
    public bool IsSilent { get; init; }

    /// <summary>
    ///     True when these exact bytes also exist as a live chunk in the same container.
    /// </summary>
    /// <remarks>
    ///     Rewriting a chunk often relocates it and frees the original range without altering the content,
    ///     so the freed copy is identical to the one still in the directory. Such a find is a stale copy,
    ///     not a recovery — counting it as recovered content overstates what was found, which for this
    ///     corpus is the difference between 35 recovered sounds and 5.
    /// </remarks>
    public bool IsDuplicate { get; init; }

    /// <summary>True when the find is content that exists nowhere else in the container.</summary>
    public bool IsUnique => !IsDuplicate && !IsSilent;

    /// <summary>Extension for the recovered bytes, chosen so the file opens in an ordinary viewer.</summary>
    public string Extension => Kind switch
    {
        CarvedKind.Wave => ".wav",
        CarvedKind.Canvas => ".png",
        _ => ".bin"
    };

    /// <summary>Stable name derived from the find site, since a free block carries no chunk name.</summary>
    public string SuggestedName => $"{Kind.ToString().ToLowerInvariant()}_{Offset:x8}";

    public override string ToString()
    {
        return $"{SuggestedName} ({Description})";
    }
}