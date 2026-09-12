namespace AweMultitool.Core.Formats.Canvas;

/// <summary>How an image stores the pixels a viewer must not draw.</summary>
public enum TransparencyKind
{
    /// <summary>Opaque, or the header does not say.</summary>
    None,

    /// <summary>
    ///     A colour key. <see cref="OmCvDecoder" /> emits alpha <c>0x00</c> or <c>0xFF</c> and nothing
    ///     between, leaving the key colour in RGB; a PNG <c>tRNS</c> chunk means the same thing.
    /// </summary>
    ColorKey,

    /// <summary>A real per-pixel alpha channel, which may hold any value in between.</summary>
    AlphaChannel
}