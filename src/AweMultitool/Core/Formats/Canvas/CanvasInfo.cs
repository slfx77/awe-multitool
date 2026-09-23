namespace AweMultitool.Core.Formats.Canvas;

/// <summary>
///     What an image declares, read without unpacking the pixels.
/// </summary>
/// <remarks>
///     <para>
///         <paramref name="Omt" /> is null for anything that is not a <c>Canv</c> chunk, and that nullability
///         is the point of the split. A loose file used to fake row stride, pack mode and palette as zeros,
///         so a browser had no way to tell a declared zero from an absent one — which made the gallery's
///         depth and size filters lie about every loose file and grew an origin special case at two call
///         sites to hide it.
///     </para>
///     <para>
///         <paramref name="Transparency" /> is <em>declared</em>, not measured: it says the store carries a
///         mechanism, not that any pixel uses it. The measured question is
///         <c>EncodedTexture.HasTransparency</c>, and the model pipeline asks that one instead, because
///         assuming transparency costs a texture its anti-aliasing.
///     </para>
/// </remarks>
public sealed record CanvasInfo(
    int Width,
    int Height,
    int Depth,
    TransparencyKind Transparency,
    OmtCanvasInfo? Omt = null)
{
    /// <summary>Whether the image declares any way of being see-through.</summary>
    public bool HasTransparency => Transparency != TransparencyKind.None;
}