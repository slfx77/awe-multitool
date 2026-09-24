// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>Retains the exact supported revision-one material fields beside their legacy interpretation.</summary>
/// <remarks>Null optional fields were absent from the selected material layout. Noncanonical flag values and
/// nonfinite inverse alpha remain original data; their presence does not establish rendering support.</remarks>
public sealed class OmMaterialSource
{
    private readonly byte[] _trailer;

    /// <summary>Captures parsed field values and takes ownership of the parser's private bounded trailer copy.</summary>
    /// <param name="inverseAlphaBits">The original IEEE 754 inverse-alpha word.</param>
    /// <param name="noFogFlag">The original unsigned no-fog flag bits.</param>
    /// <param name="diffuse">The original diffuse color channels.</param>
    /// <param name="emission">The original emission channels, absent for flat materials.</param>
    /// <param name="specular">The original specular channels, absent for flat materials.</param>
    /// <param name="ambient">The original ambient channels, absent for flat materials.</param>
    /// <param name="gouraudFlag">The original lighting flag, absent for flat materials.</param>
    /// <param name="shadedFlag">The original shading flag, present only for type two.</param>
    /// <param name="containFlag">The exact texture selector, present only for type two.</param>
    /// <param name="textureLink">The original stream link when the texture selector equals one.</param>
    /// <param name="fieldsBytesConsumed">The first byte after the known material fields, before any trailer bytes.</param>
    /// <param name="trailer">The private complete trailer, including the known two-byte word and any additional bytes.</param>
    internal OmMaterialSource(uint inverseAlphaBits, ushort noFogFlag, OmMaterialRgb16 diffuse,
        OmMaterialRgb16? emission, OmMaterialRgb16? specular, OmMaterialRgb16? ambient,
        ushort? gouraudFlag, ushort? shadedFlag, ushort? containFlag, OmStreamLinkSource? textureLink,
        int fieldsBytesConsumed, byte[] trailer)
    {
        InverseAlphaBits = inverseAlphaBits;
        NoFogFlag = noFogFlag;
        Diffuse = diffuse;
        Emission = emission;
        Specular = specular;
        Ambient = ambient;
        GouraudFlag = gouraudFlag;
        ShadedFlag = shadedFlag;
        ContainFlag = containFlag;
        TextureLink = textureLink;
        FieldsBytesConsumed = fieldsBytesConsumed;
        _trailer = trailer;
    }

    /// <summary>The original inverse-alpha bit pattern, including NaN payloads and signed zero.</summary>
    public uint InverseAlphaBits { get; }

    /// <summary>The original inverse alpha, without clamping, finite substitution or opacity conversion.</summary>
    public float InverseAlpha => BitConverter.Int32BitsToSingle(unchecked((int)InverseAlphaBits));

    /// <summary>The original two-byte no-fog field; unknown bits are retained.</summary>
    public ushort NoFogFlag { get; }

    /// <summary>The original unsigned diffuse channels.</summary>
    public OmMaterialRgb16 Diffuse { get; }

    /// <summary>The original unsigned emission channels, or null when not present.</summary>
    public OmMaterialRgb16? Emission { get; }

    /// <summary>The original unsigned specular channels, or null when not present.</summary>
    public OmMaterialRgb16? Specular { get; }

    /// <summary>The original unsigned ambient channels, or null when not present.</summary>
    public OmMaterialRgb16? Ambient { get; }

    /// <summary>The exact Gouraud field, or null when not present.</summary>
    public ushort? GouraudFlag { get; }

    /// <summary>The exact shaded field, or null when not present.</summary>
    public ushort? ShadedFlag { get; }

    /// <summary>The exact texture selector, including values other than zero or one.</summary>
    public ushort? ContainFlag { get; }

    /// <summary>The exact declared texture link; null means the selector did not request a link.</summary>
    public OmStreamLinkSource? TextureLink { get; }

    /// <summary>The byte extent occupied by known fields, excluding the entire trailer.</summary>
    public int FieldsBytesConsumed { get; }

    /// <summary>All source bytes after the known fields, privately copied and exposed without a writable API.</summary>
    public ReadOnlyMemory<byte> Trailer => _trailer;

    /// <summary>The validated complete chunk extent, including all retained trailer bytes.</summary>
    public int PayloadLength => checked(FieldsBytesConsumed + _trailer.Length);
}
