using AweMultitool.Core.Formats.Images;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Prepares texture pixels and optional authored mip or frame choices without changing export or thumbnail decoding.</summary>
internal sealed class TexturePreviewPreparation
{
    private static readonly ImageFramePolicy DefaultFramePolicy =
        new(Array.MaxLength / 4, int.MaxValue, 256, 256L * 1024 * 1024);

    /// <summary>Stores selected owned pixels and source-only metadata read through the same loose file handle.</summary>
    /// <param name="image">The independently owned preview pixels.</param>
    /// <param name="level">The selected authored level, or zero for ordinary images and OMT canvases.</param>
    /// <param name="mips">The validated DDS chain, absent for other formats or rejected metadata.</param>
    /// <param name="mipDiagnostic">An optional diagnostic that leaves a previously supported top level viewable.</param>
    /// <param name="frameIndex">The selected ordinary image frame; zero for DDS and OMT canvases.</param>
    /// <param name="frames">The bounded ordinary-image frame census, absent for other sources or malformed metadata.</param>
    /// <param name="frameDiagnostic">An optional frame-inspection limit or failure that leaves frame zero viewable.</param>
    private TexturePreviewPreparation(CanvasImage image, int level, DdsMipChainInfo? mips = null,
        string? mipDiagnostic = null, int frameIndex = 0, ImageFrameInspection? frames = null,
        string? frameDiagnostic = null)
    {
        Image = image;
        Level = level;
        Mips = mips;
        MipDiagnostic = mipDiagnostic;
        FrameIndex = frameIndex;
        Frames = frames;
        FrameDiagnostic = frameDiagnostic;
    }

    /// <summary>Gets the actual selected-level pixels; the caller owns their lifetime.</summary>
    internal CanvasImage Image { get; }

    /// <summary>Gets the zero-based authored level represented by <see cref="Image"/>.</summary>
    internal int Level { get; }

    /// <summary>Gets validated authored DDS extents; ordinary images never acquire generated mip choices.</summary>
    internal DdsMipChainInfo? Mips { get; }

    /// <summary>Gets a nonfatal strict-chain rejection while preserving the tolerant top-level result.</summary>
    internal string? MipDiagnostic { get; }

    /// <summary>Gets the selected ordinary image frame; zero retains the original export preview semantics.</summary>
    internal int FrameIndex { get; }

    /// <summary>Gets the bounded ordinary-image frame prefix without inventing choices for DDS or OMT canvases.</summary>
    internal ImageFrameInspection? Frames { get; }

    /// <summary>Gets a nonfatal inspection failure or limit while preserving an already decoded first frame.</summary>
    internal string? FrameDiagnostic { get; }

    /// <summary>Decodes the original first-frame preview and discovers authored DDS mips or bounded image frames.</summary>
    /// <param name="source">The existing source adapter retained by the initiating browser job.</param>
    /// <param name="reference">The exact selected occurrence.</param>
    /// <param name="level">Zero for normal previews; a stored lower level only for a loose DDS source.</param>
    /// <param name="cancellationToken">Cancels source opening, inspection, reads and final publication eligibility.</param>
    /// <returns>Owned pixels and copied metadata without retaining a file handle or browser state.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The requested level is negative or absent.</exception>
    /// <exception cref="NotSupportedException">A lower level was requested from a non-DDS source.</exception>
    /// <exception cref="OperationCanceledException">Preparation was canceled; no partial result is returned.</exception>
    internal static TexturePreviewPreparation Read(ITextureSource source, CanvasRef reference, int level,
        CancellationToken cancellationToken) => Read(source, reference, level, 0, cancellationToken);

    /// <summary>Decodes one selected authored mip or image frame without retaining encoded input or decoder state.</summary>
    /// <param name="source">The existing source adapter retained by the initiating browser job.</param>
    /// <param name="reference">The exact selected occurrence; the filename does not determine the decoder.</param>
    /// <param name="level">Zero for ordinary images; an authored DDS mip level otherwise.</param>
    /// <param name="frameIndex">Zero for the tolerant first frame; a later ordinary-image frame otherwise.</param>
    /// <param name="cancellationToken">Cancels file reads, decoding, metadata discovery and publication.</param>
    /// <returns>Owned pixels and copied selector metadata without retaining a file handle.</returns>
    /// <remarks>Frame discovery admits at most 256 frames and 256 MiB of decoded prefix, scratch canvas and
    /// returned pixels. Codec working storage is additional. The original first frame retains its managed-array
    /// pixel limit and remains viewable when broader metadata is malformed or exceeds those selection limits.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">A subresource index is negative, absent or exceeds the frame-count policy.</exception>
    /// <exception cref="NotSupportedException">The selected source does not expose that subresource or its frame prefix exceeds policy.</exception>
    /// <exception cref="OperationCanceledException">Preparation was canceled; no partial result is returned.</exception>
    internal static TexturePreviewPreparation Read(ITextureSource source, CanvasRef reference, int level,
        int frameIndex, CancellationToken cancellationToken) =>
        Read(source, reference, level, frameIndex, DefaultFramePolicy, cancellationToken);

    /// <summary>Prepares one texture using an explicit ordinary-frame discovery and replay policy.</summary>
    /// <param name="source">The retained source adapter; non-loose sources keep their existing decoder.</param>
    /// <param name="reference">The selected source occurrence, unchanged by this operation.</param>
    /// <param name="level">The selected DDS mip, or zero for other source kinds.</param>
    /// <param name="frameIndex">The selected ordinary image frame, or zero for DDS and OMT sources.</param>
    /// <param name="framePolicy">Bounds discovery and indexed replay, without narrowing existing first-frame decoding.</param>
    /// <param name="cancellationToken">Cancels before file opening, during reads and before returning pixels.</param>
    /// <returns>Independent pixels and source metadata from one file handle for loose sources.</returns>
    internal static TexturePreviewPreparation Read(ITextureSource source, CanvasRef reference, int level,
        int frameIndex, ImageFramePolicy framePolicy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(framePolicy);
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        cancellationToken.ThrowIfCancellationRequested();
        if (source is LooseTextureSource && reference.Origin == CanvasOrigin.LooseFile)
        {
            using var stream = File.OpenRead(reference.SourcePath);
            return ReadLoose(stream, Path.GetFileName(reference.SourcePath), level, frameIndex,
                framePolicy, cancellationToken);
        }

        if (level != 0) throw new NotSupportedException("This texture source does not expose authored DDS mip levels.");
        if (frameIndex != 0) throw new NotSupportedException("This texture source does not expose ordinary image frames.");
        var decoded = source.Decode(reference, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new TexturePreviewPreparation(decoded, 0);
    }

    /// <summary>Prepares an interactive image only after its exact input and selected surface satisfy explicit preview limits.</summary>
    /// <param name="source">The retained OMT source or stateless loose-file adapter used by the texture browser.</param>
    /// <param name="reference">The original owned occurrence; catalog dimensions are not trusted for admission.</param>
    /// <param name="level">The selected authored DDS mip, or zero for other sources.</param>
    /// <param name="frameIndex">The selected ordinary image frame, or zero for DDS and OMT.</param>
    /// <param name="policy">Pixel and edge ceilings for every decoded surface, plus the existing discovery/replay limits.</param>
    /// <param name="maximumEncodedBytes">Positive maximum exact file or OMT leaf extent, checked before metadata or pixels.</param>
    /// <param name="cancellationToken">Cancels admission, reads, decoding and final publication.</param>
    /// <returns>Independent pixels and copied metadata from the same open input used for admission.</returns>
    /// <exception cref="ArgumentException">The reference belongs to another source or a policy argument is invalid.</exception>
    /// <exception cref="NotSupportedException">The source adapter, selected subresource or encoded/decoded extent exceeds preview support.</exception>
    /// <remarks>CLI/export callers retain the original Read overloads. A bounded preview never falls back to an unbounded source decoder.</remarks>
    internal static TexturePreviewPreparation ReadBounded(ITextureSource source, CanvasRef reference, int level,
        int frameIndex, ImageFramePolicy policy, long maximumEncodedBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumEncodedBytes);
        cancellationToken.ThrowIfCancellationRequested();
        if (!source.Owns(reference)) throw new ArgumentException("The image occurrence belongs to another source.", nameof(reference));
        if (source is LooseTextureSource && reference.Origin == CanvasOrigin.LooseFile)
        {
            using var stream = File.OpenRead(reference.SourcePath);
            return ReadLooseBounded(stream, Path.GetFileName(reference.SourcePath), level, frameIndex,
                policy, maximumEncodedBytes, cancellationToken);
        }
        if (level != 0) throw new NotSupportedException("This texture source does not expose authored DDS mip levels.");
        if (frameIndex != 0) throw new NotSupportedException("This texture source does not expose ordinary image frames.");
        if (source is not OmtTextureSource omt)
            throw new NotSupportedException("This texture source does not expose a bounded preview input.");
        if (reference.Length > maximumEncodedBytes)
            throw new NotSupportedException("The encoded image exceeds the texture preview byte limit.");
        using var payload = omt.OpenPayload(reference, cancellationToken);
        return ReadCanvasBounded(payload, reference.Name, policy, maximumEncodedBytes, cancellationToken);
    }

    /// <summary>Admits loose first frames and selected DDS mips before their existing decoders allocate pixels.</summary>
    /// <param name="stream">Borrowed readable, seekable image input whose initial cursor is restored on every outcome.</param>
    /// <param name="name">The original image label used in decoder diagnostics.</param>
    /// <param name="level">The selected authored DDS mip, or zero for an ordinary image.</param>
    /// <param name="frameIndex">The selected ordinary image frame, or zero for DDS.</param>
    /// <param name="policy">First-frame pixel/edge limits and existing frame discovery/replay limits.</param>
    /// <param name="maximumEncodedBytes">Positive maximum bytes remaining from the current cursor.</param>
    /// <param name="cancellationToken">Cancels header reads, decoding and result publication.</param>
    /// <returns>Owned original pixels; malformed later metadata still permits an admitted first frame.</returns>
    /// <remarks>The decoded-prefix budget applies to frame discovery and indexed replay, not the tolerant first-frame path.
    /// Codec workspace is additional to the admitted pixel arrays. No source is reopened between checks and decoding.</remarks>
    internal static TexturePreviewPreparation ReadLooseBounded(Stream stream, string name, int level,
        int frameIndex, ImageFramePolicy policy, long maximumEncodedBytes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumEncodedBytes);
        return ReadLooseCore(stream, name, level, frameIndex, policy, maximumEncodedBytes, cancellationToken);
    }

    /// <summary>Uses existing canvas admission to bound padded scanlines, RGBA output and indexed palettes before unpacking.</summary>
    /// <param name="stream">Borrowed exact canvas range; the incoming cursor is restored and no pathname is reopened.</param>
    /// <param name="name">The original occurrence label used in diagnostics.</param>
    /// <param name="policy">Additional per-image pixel and edge ceilings; OMT has no authored selectable frame prefix.</param>
    /// <param name="maximumEncodedBytes">Positive maximum remaining encoded leaf length.</param>
    /// <param name="cancellationToken">Cancels admission, unpacking and pixel conversion.</param>
    /// <returns>Independent original RGBA after the same admitted stream is decoded.</returns>
    /// <exception cref="InvalidDataException">The declared canvas header is malformed.</exception>
    /// <exception cref="NotSupportedException">The encoded input or declared allocations exceed preview limits.</exception>
    /// <remarks>The established canvas policy additionally caps edges at 8192, palettes at 256 colors and combined
    /// raw scanlines plus RGBA at 64 MiB. These interactive limits do not change parser or original export support.</remarks>
    internal static TexturePreviewPreparation ReadCanvasBounded(Stream stream, string name, ImageFramePolicy policy,
        long maximumEncodedBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumEncodedBytes);
        cancellationToken.ThrowIfCancellationRequested();
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("Canvas preparation requires a readable, seekable stream.", nameof(stream));
        var start = stream.Position;
        try
        {
            EnforceEncodedLength(stream, maximumEncodedBytes);
            if (!OmCvDecoder.TryReadInfo(stream, out var info, cancellationToken))
                throw new InvalidDataException($"'{name}': invalid canvas preview header.");
            if (!ArchiveCanvasAdmission.Fits(info, policy.MaximumPixels) ||
                !ImageFrameDecoder.FitsDimensions(info.Width, info.Height, policy.MaximumPixels, policy.MaximumEdge))
                throw new NotSupportedException("The canvas allocations exceed the texture preview policy.");
            var image = OmCvDecoder.Decode(stream, name, out _, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new TexturePreviewPreparation(image, 0);
        }
        finally { stream.Position = start; }
    }

    /// <summary>Prepares one loose image through a borrowed handle, restoring its incoming position on every outcome.</summary>
    /// <param name="stream">A readable seekable stream positioned at the image signature; it remains open and caller-owned.</param>
    /// <param name="name">The actual source filename retained for DDS metadata, independent of the output name.</param>
    /// <param name="level">The authored DDS mip level, or zero for ordinary images.</param>
    /// <param name="frameIndex">The ordinary image frame index, or zero for DDS textures.</param>
    /// <param name="cancellationToken">Cancels reads, decoding, inspection and result publication.</param>
    /// <returns>Owned selected pixels and copied metadata without retaining the stream.</returns>
    internal static TexturePreviewPreparation ReadLoose(Stream stream, string name, int level,
        int frameIndex, CancellationToken cancellationToken) =>
        ReadLoose(stream, name, level, frameIndex, DefaultFramePolicy, cancellationToken);

    /// <summary>Shares the existing loose decoder and discovery policy across opened GUI and CLI source handles.</summary>
    /// <param name="stream">The borrowed seekable input positioned at its image signature.</param>
    /// <param name="name">The original filename used in DDS metadata.</param>
    /// <param name="level">The selected authored mip level.</param>
    /// <param name="frameIndex">The selected ordinary image frame.</param>
    /// <param name="framePolicy">The existing bounded frame discovery and replay policy.</param>
    /// <param name="cancellationToken">Cancels source reads and publication.</param>
    /// <returns>Independent pixels and metadata; the input stays open at its original position.</returns>
    internal static TexturePreviewPreparation ReadLoose(Stream stream, string name, int level,
        int frameIndex, ImageFramePolicy framePolicy, CancellationToken cancellationToken) =>
        ReadLooseCore(stream, name, level, frameIndex, framePolicy, maximumEncodedBytes: null, cancellationToken);

    /// <summary>Shares decode order while keeping bounded interactive admission separate from legacy first-frame defaults.</summary>
    /// <param name="stream">Borrowed readable, seekable input whose position is restored.</param>
    /// <param name="name">The original diagnostic image label.</param>
    /// <param name="level">The selected authored DDS mip.</param>
    /// <param name="frameIndex">The selected ordinary frame.</param>
    /// <param name="framePolicy">The existing frame discovery and replay limits.</param>
    /// <param name="maximumEncodedBytes">When present, also enforces encoded-length and first-frame/selected-mip dimension admission.</param>
    /// <param name="cancellationToken">Cancels reads, decoding and publication.</param>
    /// <returns>Owned original pixels with optional nonfatal metadata diagnostics.</returns>
    private static TexturePreviewPreparation ReadLooseCore(Stream stream, string name, int level,
        int frameIndex, ImageFramePolicy framePolicy, long? maximumEncodedBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(framePolicy);
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        cancellationToken.ThrowIfCancellationRequested();
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("Loose image preparation requires a readable, seekable stream.", nameof(stream));
        var start = stream.Position;
        try
        {
            if (maximumEncodedBytes is { } byteLimit) EnforceEncodedLength(stream, byteLimit);
            Span<byte> magic = stackalloc byte[4];
            var read = stream.ReadAtLeast(magic, magic.Length, throwOnEndOfStream: false);
            cancellationToken.ThrowIfCancellationRequested();
            stream.Position = start;
            if (DdsFile.IsDds(magic[..read]))
            {
                if (frameIndex != 0)
                    throw new NotSupportedException("DDS textures expose authored mip levels, not ordinary image frames.");
                if (maximumEncodedBytes is not null) AdmitDdsSurface(stream, name, level, framePolicy, cancellationToken);
                var image = DdsFile.ParseLevel(stream, level, name, cancellationToken);
                stream.Position = start;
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
            if (level != 0)
                throw new NotSupportedException("This texture source does not expose authored DDS mip levels.");
            return ReadFrame(stream, frameIndex, framePolicy, maximumEncodedBytes is not null, cancellationToken);
        }
        finally
        {
            stream.Position = start;
        }
    }

    /// <summary>Decodes first, then discovers frame choices without invalidating a usable first frame on later damage.</summary>
    /// <param name="stream">The borrowed seekable source held open and unchanged through this complete preparation.</param>
    /// <param name="frameIndex">The requested ordinary frame.</param>
    /// <param name="policy">The bounded discovery and selected-prefix replay policy.</param>
    /// <param name="boundFirstFrame">Whether the explicit interactive policy also limits first-frame pixels and edges.</param>
    /// <param name="cancellationToken">Cancels decoder reads, census and result publication.</param>
    /// <returns>Independent pixels and frame facts, with a nonfatal diagnostic only for first-frame fallback.</returns>
    private static TexturePreviewPreparation ReadFrame(Stream stream, int frameIndex, ImageFramePolicy policy,
        bool boundFirstFrame, CancellationToken cancellationToken)
    {
        var maximumPixels = boundFirstFrame ? policy.MaximumPixels : Array.MaxLength / 4;
        var maximumEdge = boundFirstFrame ? policy.MaximumEdge : int.MaxValue;
        var decoded = frameIndex == 0
            ? ImageFrameDecoder.Decode(stream, maximumPixels, maximumEdge, cancellationToken)
            : ImageFrameDecoder.DecodeFrame(stream, frameIndex, policy, cancellationToken);
        var rgba = MemoryMarshal.TryGetArray(decoded.Pixels, out var buffer) &&
            buffer.Offset == 0 && buffer.Count == buffer.Array!.Length ? buffer.Array : decoded.Pixels.ToArray();
        ImageFrameInspection? frames = null;
        string? diagnostic = null;
        try
        {
            frames = ImageFrameDecoder.InspectFrames(stream, policy, cancellationToken);
            if (frameIndex != 0 && frameIndex >= frames.FrameCount)
                throw new InvalidDataException("The decoded frame is outside the subsequently admitted image-frame prefix.");
            diagnostic = frames.Diagnostic;
        }
        catch (Exception error) when (frameIndex == 0 && LooseImageFile.IsDecodeFailure(error))
        {
            diagnostic = error.Message;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new TexturePreviewPreparation(new CanvasImage(decoded.Width, decoded.Height, 32, rgba), 0,
            frameIndex: frameIndex, frames: frames, frameDiagnostic: diagnostic);
    }

    /// <summary>Rejects an oversized exact encoded extent before any header or pixel read.</summary>
    /// <param name="stream">The already validated seekable input positioned at its signature.</param>
    /// <param name="maximumBytes">The positive caller-owned preview ceiling.</param>
    /// <exception cref="InvalidDataException">The cursor lies outside the captured stream extent.</exception>
    /// <exception cref="NotSupportedException">Remaining bytes exceed the preview policy.</exception>
    private static void EnforceEncodedLength(Stream stream, long maximumBytes)
    {
        var start = stream.Position;
        var length = stream.Length;
        if (start < 0 || start > length) throw new InvalidDataException("The image starts outside its source extent.");
        if (length - start > maximumBytes)
            throw new NotSupportedException("The encoded image exceeds the texture preview byte limit.");
    }

    /// <summary>Checks selected DDS dimensions using metadata only, preserving tolerant top-level and exact lower-mip semantics.</summary>
    /// <param name="stream">The same positioned source later consumed by the existing DDS decoder.</param>
    /// <param name="name">The diagnostic source name.</param>
    /// <param name="level">The authored mip whose allocation must be admitted.</param>
    /// <param name="policy">The explicit interactive pixel and edge ceilings.</param>
    /// <param name="token">Cancellation between bounded header reads and before successful admission.</param>
    /// <exception cref="NotSupportedException">The selected surface exceeds the preview dimensions.</exception>
    private static void AdmitDdsSurface(Stream stream, string name, int level, ImageFramePolicy policy, CancellationToken token)
    {
        var start = stream.Position;
        try
        {
            token.ThrowIfCancellationRequested();
            int width;
            int height;
            if (level == 0)
            {
                Span<byte> header = stackalloc byte[148];
                var count = stream.ReadAtLeast(header[..128], 128, throwOnEndOfStream: false);
                token.ThrowIfCancellationRequested();
                if (count == 128 && (BinaryPrimitives.ReadUInt32LittleEndian(header[80..]) & 4) != 0 &&
                    header.Slice(84, 4).SequenceEqual("DX10"u8))
                {
                    count += stream.ReadAtLeast(header[128..], 20, throwOnEndOfStream: false);
                    token.ThrowIfCancellationRequested();
                }
                var info = DdsFile.ReadInfo(header[..count], name);
                width = info.Width;
                height = info.Height;
            }
            else
            {
                var chain = DdsImageDecoder.InspectMipChain(stream, token);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(level, chain.Levels.Count);
                width = chain.Levels[level].Width;
                height = chain.Levels[level].Height;
            }
            if (!ImageFrameDecoder.FitsDimensions(width, height, policy.MaximumPixels, policy.MaximumEdge))
                throw new NotSupportedException("The selected DDS image dimensions exceed the texture preview policy.");
            token.ThrowIfCancellationRequested();
        }
        finally { stream.Position = start; }
    }
}
