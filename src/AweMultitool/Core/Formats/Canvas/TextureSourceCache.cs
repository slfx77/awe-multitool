using AweMultitool.Core.Formats.Images;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>
///     Answers for any reference in an install, holding at most one container's bytes.
/// </summary>
/// <remarks>
///     <para>
///         This is the one place in the tool that asks what kind of store a reference came from. Everything
///         above it — the gallery after a filter, an export of "everything shown", a mixed listing from a
///         generation-3 install — works a list it did not sort by store, and never threads a container
///         <c>byte[]</c> through its own API to do it.
///     </para>
///     <para>
///         Order work by <see cref="CanvasRef.SourcePath" /> and the cache holds; a run that does not is
///         still correct, it just re-reads. Not thread-safe — give each worker its own.
///     </para>
/// </remarks>
public sealed class TextureSourceCache : ITextureSource
{
    private OmtTextureSource? _container;

    public bool Owns(CanvasRef reference)
    {
        return true;
    }

    public CanvasImage Decode(CanvasRef reference)
    {
        return SourceFor(reference).Decode(reference);
    }

    public EncodedTexture Encode(CanvasRef reference)
    {
        return SourceFor(reference).Encode(reference);
    }

    private ITextureSource SourceFor(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);

        if (reference.Origin == CanvasOrigin.LooseFile)
        {
            return LooseTextureSource.Instance;
        }

        if (_container?.Owns(reference) != true)
        {
            _container = OmtTextureSource.Open(reference.SourcePath);
        }

        return _container;
    }
}