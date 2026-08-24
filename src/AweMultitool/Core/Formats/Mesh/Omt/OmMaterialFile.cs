using System.Numerics;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>A parsed <c>3DMa</c> chunk.</summary>
public sealed class OmMaterial
{
    public required string Name { get; init; }

    public int Version { get; init; }

    /// <summary>Material sub-type: 0 = flat colour, 1 = lit, 2 = lit with an optional texture.</summary>
    public int MaterialType { get; init; }

    /// <summary>
    /// Opacity, 0..1. The stored field is the inverse — the runtime computes the diffuse alpha as
    /// <c>1 - alphaChannel</c> — so this is already converted.
    /// </summary>
    public float Alpha { get; init; } = 1f;

    public Vector3 Diffuse { get; init; } = Vector3.One;

    public Vector3 Emission { get; init; }

    public Vector3 Specular { get; init; }

    public Vector3 Ambient { get; init; }

    public bool Gouraud { get; init; }

    /// <summary>Chunk id of the <c>Canv</c> texture, or -1 when the material is untextured.</summary>
    public int TextureChunkId { get; init; } = -1;

    public int BytesConsumed { get; init; }
}

/// <summary>
/// Reader for Open Media Toolkit <c>3DMa</c> material chunks.
/// </summary>
/// <remarks>
/// <para>Specification and evidence trail: <c>docs/formats/omt-shape.md</c>.</para>
/// <para>
/// This game ships version 1, which selects the "OMT 1.x" layout — colour channels are 16-bit RGB
/// triples with no alpha, and the texture arrives as a stream link guarded by a <c>contain</c>
/// selector. Booleans are 16-bit. The record is a fixed 52 bytes here.
/// </para>
/// </remarks>
public static class OmMaterialFile
{
    private const int MaxSupportedVersion = 3;

    /// <summary>
    /// Every material chunk carries two bytes past the end of the record the reference reader
    /// consumes — universally present across all 2183 materials in the corpus, and always the value 3.
    /// Written by the authoring tool rather than the runtime; its meaning is unknown, but accounting
    /// for it is what lets the parser assert exact chunk consumption.
    /// </summary>
    private const int TrailerSize = 2;

    public static OmMaterial Parse(ReadOnlySpan<byte> payload, string name = "material")
    {
        if (payload.Length < 4)
        {
            throw new InvalidDataException($"'{name}': material chunk is only {payload.Length} bytes.");
        }

        var p = 0;
        var version = BigEndian.I16(payload, p);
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

        var materialType = BigEndian.I16(payload, p);
        p += 2;

        // The reference reader abandons the record for unknown sub-types rather than guessing.
        if (materialType > 2)
        {
            return new OmMaterial
            {
                Name = name,
                Version = version,
                MaterialType = materialType,
                BytesConsumed = p + TrailerSize,
            };
        }

        var alphaChannel = BigEndian.F32(payload, p);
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

            gouraud = BigEndian.I16(payload, p) != 0;
            p += 2;

            if (materialType == 2)
            {
                p += 2; // shaded flag

                var contain = BigEndian.I16(payload, p);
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
            BytesConsumed = p + TrailerSize,
        };
    }

    /// <summary>Reads a 16-bit-per-channel RGB triple and normalises it to 0..1.</summary>
    private static Vector3 ReadRgb(ReadOnlySpan<byte> payload, ref int p)
    {
        var r = BigEndian.U16(payload, p);
        var g = BigEndian.U16(payload, p + 2);
        var b = BigEndian.U16(payload, p + 4);
        p += 6;
        return new Vector3(r / 65535f, g / 65535f, b / 65535f);
    }
}
