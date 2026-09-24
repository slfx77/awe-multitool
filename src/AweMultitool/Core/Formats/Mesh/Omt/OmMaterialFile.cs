using System.Numerics;
using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>
///     Reader for Open Media Toolkit <c>3DMa</c> material chunks.
/// </summary>
/// <remarks>
///     <para>Specification and evidence trail: <c>docs/formats/omt-shape.md</c>.</para>
///     <para>
///         This game ships version 1, which selects the "OMT 1.x" layout — color channels are 16-bit RGB
///         triples with no alpha, and the texture arrives as a stream link guarded by a <c>contain</c>
///         selector. Booleans are 16-bit. The filled texture-link form occupies 52 bytes including the
///         observed trailer; other forms are shorter. Source parsing also retains additional trailer bytes.
///     </para>
/// </remarks>
public static class OmMaterialFile
{
    private const int MaxSupportedVersion = 3;

    /// <summary>The complete source-material allocation ceiling, including uninterpreted trailer bytes.</summary>
    public const int MaximumSourcePayloadBytes = 1024 * 1024;

    /// <summary>
    ///     Every material chunk carries two bytes past the end of the record the reference reader
    ///     consumes — universally present across all 2183 materials in the corpus, and always the value 3.
    ///     Written by the authoring tool rather than the runtime; its meaning is unknown, but accounting
    ///     for it is what lets the parser assert exact chunk consumption.
    /// </summary>
    private const int TrailerSize = 2;

    /// <summary>Parses the supported authored material layout without copying its payload.</summary>
    /// <param name="payload">The material bytes, optionally followed by unrelated data.</param>
    /// <param name="name">The source material name used for output and diagnostics.</param>
    /// <returns>The decoded values, original texture link, and declared consumed extent.</returns>
    public static OmMaterial Parse(ReadOnlySpan<byte> payload, string name = "material") =>
        Parse(new BorrowedBinaryReader(payload), name);

    /// <summary>Parses the material at a borrowed stream's current position using bounded field reads.</summary>
    /// <param name="stream">The readable, seekable material payload; ownership remains with the caller.</param>
    /// <param name="name">The source material name used for output and diagnostics.</param>
    /// <param name="cancellationToken">Cancels before and between field reads.</param>
    /// <returns>The same material values as the span parser.</returns>
    /// <exception cref="NotSupportedException">A recognized version uses an unsupported material layout.</exception>
    /// <remarks>The incoming stream position is restored on success, failure, or cancellation.</remarks>
    public static OmMaterial Parse(Stream stream, string name = "material", CancellationToken cancellationToken = default)
    {
        var payload = new BorrowedBinaryReader(stream, cancellationToken);
        var position = stream.Position;
        try { return Parse(payload, name); }
        finally { stream.Position = position; }
    }

    /// <summary>Retains every field and trailer byte from one complete supported material chunk.</summary>
    /// <param name="payload">Exactly one material payload, including its complete trailer.</param>
    /// <param name="name">The source material name used in the existing interpretation and diagnostics.</param>
    /// <param name="cancellationToken">Cancels before parsing, between fields and during trailer copying.</param>
    /// <returns>The unchanged interpreted material with its original values attached through <see cref="OmMaterial.Source"/>.</returns>
    /// <exception cref="NotSupportedException">The revision or type has no source-preserving layout.</exception>
    /// <exception cref="InvalidDataException">The payload is truncated or exceeds the bounded allocation limit.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested; no input is owned.</exception>
    public static OmMaterial ParseSource(ReadOnlySpan<byte> payload, string name = "material",
        CancellationToken cancellationToken = default) => ParseSource(new BorrowedBinaryReader(payload), name, cancellationToken);

    /// <summary>Preserves one bounded material payload from a borrowed readable, seekable stream.</summary>
    /// <param name="stream">The material starts at the current position and extends through the stream's captured end.</param>
    /// <param name="name">The source material name used in output and diagnostics.</param>
    /// <param name="cancellationToken">Cancels field reads and bounded trailer copying.</param>
    /// <returns>The legacy interpretation and complete source metadata without retaining the stream.</returns>
    /// <exception cref="NotSupportedException">Only revision one and material types zero through two are supported.</exception>
    /// <exception cref="InvalidDataException">The material is truncated or exceeds the source allocation ceiling.</exception>
    /// <remarks>The input remains open and its incoming position is restored on success, failure and cancellation.</remarks>
    public static OmMaterial ParseSource(Stream stream, string name = "material", CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var payload = new BorrowedBinaryReader(stream, cancellationToken);
        var position = stream.Position;
        try { return ParseSource(payload, name, cancellationToken); }
        finally { stream.Position = position; }
    }

    /// <summary>Validates the source allocation boundary and translates truncated field ranges into malformed-input failures.</summary>
    /// <param name="payload">The complete borrowed material extent.</param>
    /// <param name="name">The source material label.</param>
    /// <param name="cancellationToken">The independent source parsing lifetime.</param>
    /// <returns>One fully retained supported material.</returns>
    internal static OmMaterial ParseSource(BorrowedBinaryReader payload, string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (payload.Length > MaximumSourcePayloadBytes)
            throw new InvalidDataException($"'{name}': material payload exceeds {MaximumSourcePayloadBytes} bytes.");
        try { return Parse(payload, name, preserveSource: true, cancellationToken); }
        catch (ArgumentOutOfRangeException failure)
        { throw new InvalidDataException($"'{name}': material fields or trailer exceed the captured payload.", failure); }
    }

    /// <summary>Interprets the same supported material fields from borrowed bytes or a bounded stream.</summary>
    /// <param name="payload">The material's captured extent and cancellation.</param>
    /// <param name="name">The source material name used for output and diagnostics.</param>
    /// <returns>Owned values without retaining the source.</returns>
    internal static OmMaterial Parse(BorrowedBinaryReader payload, string name) =>
        Parse(payload, name, preserveSource: false, CancellationToken.None);

    /// <summary>Shares the authored layout between the compatible preview and strict source-preserving entry points.</summary>
    /// <param name="payload">The captured material extent.</param>
    /// <param name="name">The diagnostic material name.</param>
    /// <param name="preserveSource">Whether original fields and complete trailing bytes must be retained.</param>
    /// <param name="cancellationToken">Cancels source capture even when the reader borrows an in-memory span.</param>
    /// <returns>The existing interpretation, optionally accompanied by its exact source fields.</returns>
    private static OmMaterial Parse(BorrowedBinaryReader payload, string name, bool preserveSource,
        CancellationToken cancellationToken)
    {
        payload.CheckCancellation();
        cancellationToken.ThrowIfCancellationRequested();
        if (payload.Length < 4)
        {
            throw new InvalidDataException($"'{name}': material chunk is only {payload.Length} bytes.");
        }

        var p = 0;
        var version = ReadInt16(payload, p);
        p += 2;

        if (preserveSource && version != 1)
            throw new NotSupportedException($"'{name}': source material revision {version} is unsupported; revision one is required.");

        if (version > MaxSupportedVersion)
        {
            throw new InvalidDataException(
                $"'{name}': material version {version} exceeds the maximum known version {MaxSupportedVersion}.");
        }

        if (version > 1)
        {
            throw new NotSupportedException(
                $"'{name}': material version {version} uses the modern layout, which is not implemented " +
                "(this game ships version 1).");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var materialType = ReadInt16(payload, p);
        p += 2;

        if (preserveSource && materialType is < 0 or > 2)
            throw new NotSupportedException($"'{name}': source material type {materialType} is unsupported; types zero through two are required.");

        // The reference reader abandons the record for unknown sub-types rather than guessing.
        if (materialType > 2)
        {
            return new OmMaterial
            {
                Name = name,
                Version = version,
                MaterialType = materialType,
                BytesConsumed = p + TrailerSize
            };
        }

        cancellationToken.ThrowIfCancellationRequested();
        var alphaBits = ReadUInt32(payload, p);
        var alphaChannel = BitConverter.Int32BitsToSingle(unchecked((int)alphaBits));
        p += 4;
        cancellationToken.ThrowIfCancellationRequested();
        var noFogFlag = preserveSource ? unchecked((ushort)ReadInt16(payload, p)) : (ushort)0;
        p += 2;

        Vector3 emission = default, specular = default, ambient = default;
        Vector3 diffuse;
        var gouraud = false;
        var textureChunkId = -1;
        OmMaterialRgb16? sourceEmission = null, sourceSpecular = null, sourceAmbient = null;
        OmMaterialRgb16 sourceDiffuse;
        ushort? gouraudFlag = null, shadedFlag = null, containFlag = null;
        OmStreamLinkSource? textureLink = null;

        if (materialType == 0)
        {
            sourceDiffuse = ReadRgb(payload, ref p, cancellationToken);
            diffuse = sourceDiffuse.Normalize();
        }
        else
        {
            sourceEmission = ReadRgb(payload, ref p, cancellationToken);
            emission = sourceEmission.Value.Normalize();
            sourceDiffuse = ReadRgb(payload, ref p, cancellationToken);
            diffuse = sourceDiffuse.Normalize();
            sourceSpecular = ReadRgb(payload, ref p, cancellationToken);
            specular = sourceSpecular.Value.Normalize();
            sourceAmbient = ReadRgb(payload, ref p, cancellationToken);
            ambient = sourceAmbient.Value.Normalize();

            cancellationToken.ThrowIfCancellationRequested();
            gouraudFlag = unchecked((ushort)ReadInt16(payload, p));
            gouraud = gouraudFlag != 0;
            p += 2;

            if (materialType == 2)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (preserveSource) shadedFlag = unchecked((ushort)ReadInt16(payload, p));
                p += 2;

                cancellationToken.ThrowIfCancellationRequested();
                var contain = ReadInt16(payload, p);
                containFlag = unchecked((ushort)contain);
                p += 2;

                if (contain == 1)
                {
                    if (preserveSource)
                    {
                        textureLink = OmStreamLinkSource.Read(payload, ref p, name, cancellationToken);
                        textureChunkId = textureLink.ChunkId ?? -1;
                    }
                    else textureChunkId = OmShapeFile.ReadStreamLink(payload, ref p, name, 0);
                }
            }
        }

        OmMaterialSource? source = null;
        if (preserveSource)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = payload.Length - p;
            if (remaining < TrailerSize)
                throw new InvalidDataException($"'{name}': material is missing its complete two-byte trailer.");
            var trailer = new byte[checked((int)remaining)];
            for (var copied = 0; copied < trailer.Length;)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var count = Math.Min(4096, trailer.Length - copied);
                payload.Read(p + copied, trailer.AsSpan(copied, count));
                copied += count;
            }
            cancellationToken.ThrowIfCancellationRequested();
            source = new OmMaterialSource(alphaBits, noFogFlag, sourceDiffuse, sourceEmission, sourceSpecular,
                sourceAmbient, gouraudFlag, shadedFlag, containFlag, textureLink, p, trailer);
        }

        return new OmMaterial
        {
            Name = name,
            Version = version,
            MaterialType = materialType,
            Alpha = float.IsFinite(alphaChannel) ? Math.Clamp(1f - alphaChannel, 0f, 1f) : 1f,
            Diffuse = diffuse,
            Emission = emission,
            Specular = specular,
            Ambient = ambient,
            Gouraud = gouraud,
            TextureChunkId = textureChunkId,
            BytesConsumed = p + TrailerSize,
            Source = source
        };
    }

    /// <summary>Reads an exact unsigned 16-bit-per-channel RGB triple before any preview interpretation.</summary>
    /// <param name="payload">The bounded material extent.</param>
    /// <param name="p">The field offset, advanced through the six-byte triple.</param>
    /// <param name="cancellationToken">Cancels before the fixed-size field read.</param>
    /// <returns>The authored unsigned channels without color conversion.</returns>
    private static OmMaterialRgb16 ReadRgb(BorrowedBinaryReader payload, ref int p, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Span<byte> bytes = stackalloc byte[6];
        payload.Read(p, bytes);
        var r = BigEndian.U16(bytes, 0);
        var g = BigEndian.U16(bytes, 2);
        var b = BigEndian.U16(bytes, 4);
        p += 6;
        return new OmMaterialRgb16(r, g, b);
    }

    /// <summary>Reads one authored signed two-byte field through the common bounded reader.</summary>
    /// <param name="payload">The material extent and cancellation.</param>
    /// <param name="offset">The material-relative field offset.</param>
    /// <returns>The big-endian signed value.</returns>
    private static short ReadInt16(BorrowedBinaryReader payload, int offset)
    {
        Span<byte> bytes = stackalloc byte[2];
        payload.Read(offset, bytes);
        return BigEndian.I16(bytes, 0);
    }

    /// <summary>Reads one authored four-byte word without changing its bit pattern.</summary>
    /// <param name="payload">The material extent and cancellation.</param>
    /// <param name="offset">The material-relative field offset.</param>
    /// <returns>The exact unsigned big-endian word.</returns>
    private static uint ReadUInt32(BorrowedBinaryReader payload, int offset)
    {
        Span<byte> bytes = stackalloc byte[4];
        payload.Read(offset, bytes);
        return BigEndian.U32(bytes, 0);
    }
}
