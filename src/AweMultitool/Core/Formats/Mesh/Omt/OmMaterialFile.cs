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
///         This game ships version 1, which selects the "OMT 1.x" layout — colour channels are 16-bit RGB
///         triples with no alpha, and the texture arrives as a stream link guarded by a <c>contain</c>
///         selector. Booleans are 16-bit. The record is a fixed 52 bytes here.
///     </para>
/// </remarks>
public static class OmMaterialFile
{
    private const int MaxSupportedVersion = 3;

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

    /// <summary>Interprets the same supported material fields from borrowed bytes or a bounded stream.</summary>
    /// <param name="payload">The material's captured extent and cancellation.</param>
    /// <param name="name">The source material name used for output and diagnostics.</param>
    /// <returns>Owned values without retaining the source.</returns>
    internal static OmMaterial Parse(BorrowedBinaryReader payload, string name)
    {
        payload.CheckCancellation();
        if (payload.Length < 4)
        {
            throw new InvalidDataException($"'{name}': material chunk is only {payload.Length} bytes.");
        }

        var p = 0;
        var version = ReadInt16(payload, p);
        p += 2;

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

        var materialType = ReadInt16(payload, p);
        p += 2;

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

        var alphaChannel = ReadFloat32(payload, p);
        p += 4;
        p += 2; // no-fog flag

        Vector3 emission = default, specular = default, ambient = default;
        Vector3 diffuse;
        var gouraud = false;
        var textureChunkId = -1;

        if (materialType == 0)
        {
            diffuse = ReadRgb(payload, ref p);
        }
        else
        {
            emission = ReadRgb(payload, ref p);
            diffuse = ReadRgb(payload, ref p);
            specular = ReadRgb(payload, ref p);
            ambient = ReadRgb(payload, ref p);

            gouraud = ReadInt16(payload, p) != 0;
            p += 2;

            if (materialType == 2)
            {
                p += 2; // shaded flag

                var contain = ReadInt16(payload, p);
                p += 2;

                if (contain == 1)
                {
                    textureChunkId = OmShapeFile.ReadStreamLink(payload, ref p, name, 0);
                }
            }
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
            BytesConsumed = p + TrailerSize
        };
    }

    /// <summary>Reads a 16-bit-per-channel RGB triple and normalizes it to 0..1.</summary>
    /// <param name="payload">The bounded material extent.</param>
    /// <param name="p">The field offset, advanced through the six-byte triple.</param>
    /// <returns>The authored unsigned channel values normalized without color conversion.</returns>
    private static Vector3 ReadRgb(BorrowedBinaryReader payload, ref int p)
    {
        Span<byte> bytes = stackalloc byte[6];
        payload.Read(p, bytes);
        var r = BigEndian.U16(bytes, 0);
        var g = BigEndian.U16(bytes, 2);
        var b = BigEndian.U16(bytes, 4);
        p += 6;
        return new Vector3(r / 65535f, g / 65535f, b / 65535f);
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

    /// <summary>Reads one authored floating-point field without changing its bit interpretation.</summary>
    /// <param name="payload">The material extent and cancellation.</param>
    /// <param name="offset">The material-relative field offset.</param>
    /// <returns>The big-endian single-precision value, including nonfinite source values.</returns>
    private static float ReadFloat32(BorrowedBinaryReader payload, int offset)
    {
        Span<byte> bytes = stackalloc byte[4];
        payload.Read(offset, bytes);
        return BigEndian.F32(bytes, 0);
    }
}
