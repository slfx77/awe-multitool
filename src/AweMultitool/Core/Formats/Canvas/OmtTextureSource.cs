using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Images;
using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Serves canvas occurrences from one retained file handle or an already materialized container.</summary>
/// <remarks>Each operation has an independent cursor. Disposal rejects new reads and defers handle release until admitted reads finish.</remarks>
public sealed class OmtTextureSource : ITextureSource, IDisposable, IAsyncDisposable
{
    /// <summary>Maximum encoded leaf copied for thumbnail hashing; larger canvases use streaming decoding.</summary>
    public const int MaximumPayloadSnapshotBytes = 16 * 1024 * 1024;
    private readonly RetainedReadOnlySource _source;

    /// <summary>Uses existing caller-owned bytes without copying the containing payload.</summary>
    /// <param name="omtPath">The source identity carried by canvas references.</param>
    /// <param name="container">Already materialized bytes that must remain unchanged during reads.</param>
    public OmtTextureSource(string omtPath, byte[] container)
    {
        ArgumentNullException.ThrowIfNull(omtPath);
        ArgumentNullException.ThrowIfNull(container);
        Path = omtPath;
        _source = new RetainedReadOnlySource(container);
    }

    /// <summary>Accepts ownership of a retained source and its captured extent.</summary>
    /// <param name="omtPath">The original pathname retained as identity.</param>
    /// <param name="source">The owned readable source.</param>
    private OmtTextureSource(string omtPath, RetainedReadOnlySource source)
    {
        Path = omtPath;
        _source = source;
    }

    /// <summary>The source identity, which is not reopened during reads.</summary>
    public string Path { get; }

    /// <summary>The captured extent, independent of subsequently replaced pathnames.</summary>
    public long Length => _source.Length;

    /// <summary>Checks source identity without acquiring a read.</summary>
    /// <param name="reference">The occurrence to test.</param>
    /// <returns>Whether this non-loose occurrence belongs to the same container identity.</returns>
    public bool Owns(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return reference.Origin != CanvasOrigin.LooseFile &&
               string.Equals(reference.SourcePath, Path, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads directory occurrences without buffering the container.</summary>
    /// <param name="cancellationToken">Cancels metadata reads and header probes.</param>
    /// <returns>The directory's ordered canvas occurrences.</returns>
    public IReadOnlyList<CanvasRef> ReadLive(CancellationToken cancellationToken = default)
    {
        using var stream = OpenRange(0, Length, cancellationToken);
        return CanvasCatalog.ReadLive(Path, stream, cancellationToken);
    }

    /// <summary>Carves canvases while retaining the same source for the entire scan.</summary>
    /// <param name="cancellationToken">Cancels scanning, decoding, and duplicate comparison.</param>
    /// <returns>Recovered occurrences with original offsets and duplicate flags.</returns>
    public IReadOnlyList<CanvasRef> Recover(CancellationToken cancellationToken = default)
    {
        using var stream = OpenRange(0, Length, cancellationToken);
        return CanvasCatalog.Recover(Path, stream, cancellationToken);
    }

    /// <summary>Copies one small leaf for thumbnail hashing without exposing the containing bytes.</summary>
    /// <param name="reference">The owned occurrence, limited to <see cref="MaximumPayloadSnapshotBytes"/>.</param>
    /// <param name="cancellationToken">Cancels before allocation and between bounded reads.</param>
    /// <returns>Independent bytes containing exactly the selected leaf.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The range is invalid or exceeds the copy limit.</exception>
    public byte[] ReadPayload(CanvasRef reference, CancellationToken cancellationToken = default)
    {
        ValidateReference(reference);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reference.Length, MaximumPayloadSnapshotBytes);
        using var stream = OpenRange(reference.Offset, reference.Length, cancellationToken);
        var bytes = new byte[reference.Length];
        var offset = 0;
        while (offset < bytes.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = stream.Read(bytes.AsSpan(offset, Math.Min(64 * 1024, bytes.Length - offset)));
            if (read == 0)
                throw new EndOfStreamException("The canvas payload ended before its declared extent.");
            offset += read;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return bytes;
    }

    /// <summary>Opens an exact leaf cursor without copying bytes or reopening the container pathname.</summary>
    /// <param name="reference">The occurrence owned by this source.</param>
    /// <param name="cancellationToken">Cancels admission before acquiring a retained read.</param>
    /// <returns>A caller-owned cursor retaining the original source until disposed.</returns>
    internal Stream OpenPayload(CanvasRef reference, CancellationToken cancellationToken)
    {
        ValidateReference(reference);
        return OpenRange(reference.Offset, reference.Length, cancellationToken);
    }

    /// <summary>Decodes an owned occurrence through an independent bounded cursor.</summary>
    /// <param name="reference">The canvas occurrence in this source.</param>
    /// <returns>The decoded RGBA image.</returns>
    public CanvasImage Decode(CanvasRef reference) => Decode(reference, CancellationToken.None);

    /// <summary>Decodes directly without a whole-container or encoded-leaf copy.</summary>
    /// <param name="reference">The canvas occurrence in this source.</param>
    /// <param name="cancellationToken">Cancels reads, unpacking, and pixel conversion.</param>
    /// <returns>The decoded RGBA image.</returns>
    public CanvasImage Decode(CanvasRef reference, CancellationToken cancellationToken)
    {
        ValidateReference(reference);
        using var stream = OpenRange(reference.Offset, reference.Length, cancellationToken);
        return OmCvDecoder.Decode(stream, reference.Name, out _, cancellationToken);
    }

    /// <summary>Encodes one canvas as PNG with the existing binary alpha classification.</summary>
    /// <param name="reference">The canvas occurrence to encode.</param>
    /// <returns>PNG bytes and decoded image facts.</returns>
    public EncodedTexture Encode(CanvasRef reference) => Encode(reference, CancellationToken.None);

    /// <summary>Decodes with cancellation and encodes pixels without retaining source bytes.</summary>
    /// <param name="reference">The canvas occurrence to encode.</param>
    /// <param name="cancellationToken">Cancels decoding, shared PNG encoding and alpha analysis.</param>
    /// <returns>PNG bytes and decoded image facts.</returns>
    public EncodedTexture Encode(CanvasRef reference, CancellationToken cancellationToken)
    {
        ValidateReference(reference);
        using var stream = OpenRange(reference.Offset, reference.Length, cancellationToken);
        var image = OmCvDecoder.Decode(stream, reference.Name, out _, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var encoded = EncodeImage(image, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return encoded;
    }

    /// <summary>Opens one read-only handle without reading or copying the payload.</summary>
    /// <param name="omtPath">The pathname to open once.</param>
    /// <returns>An owning source that the caller must dispose after retiring its consumers.</returns>
    public static OmtTextureSource Open(string omtPath)
    {
        ArgumentNullException.ThrowIfNull(omtPath);
        return new OmtTextureSource(omtPath, RetainedReadOnlySource.OpenFile(omtPath));
    }

    /// <summary>Encodes a canvas already held by a model reader without copying its encoded bytes.</summary>
    /// <param name="payload">The materialized canvas leaf.</param>
    /// <param name="name">The diagnostic canvas name.</param>
    /// <returns>PNG pixels and binary alpha classification identical to the streaming source.</returns>
    public static EncodedTexture Encode(ReadOnlySpan<byte> payload, string name = "canvas") =>
        Encode(payload, name, CancellationToken.None);

    /// <summary>Decodes borrowed canvas bytes and prepares PNG pixels through one cancellation lifetime.</summary>
    /// <param name="payload">The original encoded canvas, borrowed without mutation.</param>
    /// <param name="name">The canvas label used in decoder diagnostics.</param>
    /// <param name="cancellationToken">Cancels decoding, shared PNG encoding and alpha analysis.</param>
    /// <returns>Independent PNG bytes, dimensions and the existing binary alpha classification.</returns>
    /// <exception cref="OperationCanceledException">The request is canceled before a result is returned.</exception>
    public static EncodedTexture Encode(ReadOnlySpan<byte> payload, string name, CancellationToken cancellationToken) =>
        Encode(new BorrowedBinaryReader(payload, cancellationToken), name);

    /// <summary>Encodes a borrowed canvas stream without buffering its complete encoded payload.</summary>
    /// <param name="stream">The readable, seekable stream at the canvas; its incoming position is restored.</param>
    /// <param name="name">The source canvas label used in diagnostics.</param>
    /// <param name="cancellationToken">Cancels reads, decoding, shared PNG encoding and alpha analysis.</param>
    /// <returns>Owned PNG pixels with the same binary alpha classification as the span path.</returns>
    /// <remarks>The stream remains open. The caller closes any source and fingerprint ownership.</remarks>
    public static EncodedTexture Encode(Stream stream, string name = "canvas", CancellationToken cancellationToken = default)
    {
        var payload = new BorrowedBinaryReader(stream, cancellationToken);
        var position = stream.Position;
        try { return Encode(payload, name); }
        finally { stream.Position = position; }
    }

    /// <summary>Shares decoding and PNG preparation for borrowed spans and retained canvas ranges.</summary>
    /// <param name="payload">The captured canvas extent with optional parse cancellation.</param>
    /// <param name="name">The source canvas label used in diagnostics.</param>
    /// <param name="beforePixels">Optional owner admission using the exact decoder header before pixel allocation.</param>
    /// <returns>Owned encoded pixels, dimensions, and binary alpha facts.</returns>
    internal static EncodedTexture Encode(BorrowedBinaryReader payload, string name,
        Action<CanvasInfo>? beforePixels = null)
    {
        var image = OmCvDecoder.Decode(payload, name, out _, beforePixels);
        payload.CheckCancellation();
        var encoded = EncodeImage(image, payload.CancellationToken);
        payload.CheckCancellation();
        return encoded;
    }

    /// <summary>Rejects new reads immediately and closes the handle when admitted reads finish.</summary>
    /// <remarks>This method does not wait for decoding; use <see cref="DisposeAsync"/> to await release.</remarks>
    public void Dispose() => _source.Dispose();

    /// <summary>Rejects new reads and asynchronously waits for admitted reads and handle release.</summary>
    /// <returns>The completion of actual source retirement.</returns>
    public ValueTask DisposeAsync() => _source.DisposeAsync();

    /// <summary>Admits an independent cursor that retains the source until the operation finishes.</summary>
    /// <param name="offset">The source-relative start.</param>
    /// <param name="length">The bounded extent.</param>
    /// <param name="cancellationToken">Rejects canceled work before admission.</param>
    /// <returns>A cursor retaining the array or handle.</returns>
    /// <exception cref="ObjectDisposedException">This texture source is retired.</exception>
    private Stream OpenRange(long offset, long length, CancellationToken cancellationToken)
    {
        try { return _source.OpenRead(offset, length, cancellationToken); }
        catch (ObjectDisposedException)
        {
            throw new ObjectDisposedException(GetType().FullName);
        }
    }

    /// <summary>Rejects foreign or out-of-range occurrences before allocating output.</summary>
    /// <param name="reference">The requested occurrence.</param>
    private void ValidateReference(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!Owns(reference))
            throw new ArgumentException("The canvas occurrence belongs to another source.", nameof(reference));
        ArgumentOutOfRangeException.ThrowIfNegative(reference.Offset);
        ArgumentOutOfRangeException.ThrowIfNegative(reference.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reference.Offset, Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reference.Length, Length - reference.Offset);
    }

    /// <summary>Encodes pixels and measures transparency through Shared while retaining OmCv's binary alpha policy.</summary>
    /// <param name="image">The decoded straight RGBA pixels, borrowed unchanged during encoding.</param>
    /// <param name="cancellationToken">Cancels PNG compression and the bounded alpha scan.</param>
    /// <returns>PNG artwork and dimensions; OmCv continues to report no soft-alpha interpretation.</returns>
    private static EncodedTexture EncodeImage(CanvasImage image, CancellationToken cancellationToken)
    {
        var png = PngExporter.Encode(new DecodedImage(image.Width, image.Height, image.Rgba), cancellationToken);
        var alpha = ImageAlphaAnalyzer.Analyze(image.Rgba, cancellationToken);
        return new EncodedTexture(png, image.Width, image.Height, alpha.HasTransparency, false);
    }
}
