using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Prepares texture pixels and optional authored DDS mip choices without changing export or thumbnail decoding.</summary>
internal sealed class TexturePreviewPreparation
{
    /// <summary>Stores the selected owned image and source-only metadata from the same loose DDS handle.</summary>
    /// <param name="image">The independently owned preview pixels.</param>
    /// <param name="level">The selected authored level, or zero for ordinary images and OMT canvases.</param>
    /// <param name="mips">The validated DDS chain, absent for other formats or rejected metadata.</param>
    /// <param name="mipDiagnostic">An optional diagnostic that leaves a previously supported top level viewable.</param>
    private TexturePreviewPreparation(CanvasImage image, int level, DdsMipChainInfo? mips = null,
        string? mipDiagnostic = null)
    {
        Image = image;
        Level = level;
        Mips = mips;
        MipDiagnostic = mipDiagnostic;
    }

    /// <summary>Gets the actual selected-level pixels; the caller owns their lifetime.</summary>
    internal CanvasImage Image { get; }

    /// <summary>Gets the zero-based authored level represented by <see cref="Image"/>.</summary>
    internal int Level { get; }

    /// <summary>Gets validated authored DDS extents; ordinary images never acquire generated mip choices.</summary>
    internal DdsMipChainInfo? Mips { get; }

    /// <summary>Gets a nonfatal strict-chain rejection while preserving the tolerant top-level result.</summary>
    internal string? MipDiagnostic { get; }

    /// <summary>Decodes one source occurrence and inspects only supported loose DDS files for stored levels.</summary>
    /// <param name="source">The existing source adapter retained by the initiating browser job.</param>
    /// <param name="reference">The exact selected occurrence.</param>
    /// <param name="level">Zero for normal previews; a stored lower level only for a loose DDS source.</param>
    /// <param name="cancellationToken">Cancels source opening, inspection, reads and final publication eligibility.</param>
    /// <returns>Owned pixels and copied metadata without retaining a file handle or browser state.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The requested level is negative or absent.</exception>
    /// <exception cref="NotSupportedException">A lower level was requested from a non-DDS source.</exception>
    /// <exception cref="OperationCanceledException">Preparation was canceled; no partial result is returned.</exception>
    internal static TexturePreviewPreparation Read(ITextureSource source, CanvasRef reference, int level,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        cancellationToken.ThrowIfCancellationRequested();
        if (source is LooseTextureSource && reference.Origin == CanvasOrigin.LooseFile)
        {
            using var stream = File.OpenRead(reference.SourcePath);
            Span<byte> magic = stackalloc byte[4];
            var read = stream.ReadAtLeast(magic, magic.Length, throwOnEndOfStream: false);
            cancellationToken.ThrowIfCancellationRequested();
            stream.Position = 0;
            if (DdsFile.IsDds(magic[..read]))
            {
                var image = DdsFile.ParseLevel(stream, level, Path.GetFileName(reference.SourcePath), cancellationToken);
                stream.Position = 0;
                DdsMipChainInfo? mips = null;
                string? diagnostic = null;
                try { mips = DdsImageDecoder.InspectMipChain(stream, cancellationToken); }
                catch (Exception error) when (level == 0 && LooseImageFile.IsDecodeFailure(error))
                {
                    diagnostic = error.Message;
                }
                cancellationToken.ThrowIfCancellationRequested();
                return new TexturePreviewPreparation(image, level, mips, diagnostic);
            }
        }

        if (level != 0) throw new NotSupportedException("This texture source does not expose authored DDS mip levels.");
        var decoded = source.Decode(reference, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new TexturePreviewPreparation(decoded, 0);
    }
}
