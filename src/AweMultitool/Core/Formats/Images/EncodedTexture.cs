namespace AweMultitool.Core.Formats.Images;

/// <summary>
///     An image in the form its store already held it, plus the two facts a material needs.
/// </summary>
/// <param name="Png">
///     PNG bytes. For a loose PNG these are the file's own bytes untouched, so the decode the model
///     pipeline would otherwise pay for never happens.
/// </param>
/// <param name="HasTransparency">
///     Measured, not declared: some pixel is not fully opaque. Assuming it instead costs a texture its
///     anti-aliasing, because alpha testing cannot anti-alias.
/// </param>
/// <param name="HasSoftAlpha">
///     Measured: some pixel's alpha is strictly between 0 and 255. False for every OMT canvas by
///     construction, and that is the difference between a texture that alpha-tests correctly and one
///     that must blend.
/// </param>
public sealed record EncodedTexture(
    byte[] Png,
    int Width,
    int Height,
    bool HasTransparency,
    bool HasSoftAlpha);