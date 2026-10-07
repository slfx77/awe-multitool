namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Bounds decoded OMT allocations before archive previews or thumbnails unpack a canvas.</summary>
/// <remarks>Admission is narrower than parser support: oversized declarations remain extractable.
/// Header inspection does not allocate a palette or pixel surfaces. Admission conservatively retains the
/// established full raw-surface-plus-RGBA budget even though decoding now reuses one raw scanline.
/// An indexed palette is bounded independently to the 256 colors addressable by the supported one-,
/// four- and eight-bit pixels.</remarks>
internal static class ArchiveCanvasAdmission
{
    /// <summary>Checks actual parsed dimensions, stride and palette metadata before complete decoding.</summary>
    /// <param name="info">Metadata read from the same immutable leaf subsequently decoded.</param>
    /// <param name="maximumPixels">The caller's additional positive RGBA pixel-area ceiling.</param>
    /// <returns>Whether all image surfaces and the optional palette fit this bounded archive path.</returns>
    internal static bool Fits(CanvasInfo info, long maximumPixels)
    {
        if (info.Omt is not { } omt ||
            info.Width is <= 0 or > OmtThumbnailProducer.MaximumCachedSourceEdge ||
            info.Height is <= 0 or > OmtThumbnailProducer.MaximumCachedSourceEdge ||
            omt.RowBytes <= 0 || omt.PaletteEntries is < 0 or > 256)
            return false;
        var pixels = (long)info.Width * info.Height;
        return pixels <= maximumPixels &&
            pixels * 4 + (long)omt.RowBytes * info.Height <= OmtThumbnailProducer.MaximumCachedDecodeBytes;
    }
}
