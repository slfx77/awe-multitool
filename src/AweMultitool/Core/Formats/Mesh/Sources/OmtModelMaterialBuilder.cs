// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Omt;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Projects supported OMT material fields without resolving links, loading images or inventing engine state.</summary>
/// <remarks>The local format notes establish the type declarations, inverse opacity and clockwise-front culling.
/// The legacy preview supplies the explicitly labeled texture-combiner convention. Lighting interpolation,
/// fog and sorting remain native state with diagnostics; the projection does not establish renderer parity.</remarks>
public static class OmtModelMaterialBuilder
{
    private const int TrailerSegmentBytes = 192 * 1024;

    /// <summary>Retains one material occurrence and the polygon raster fields that determine its variant.</summary>
    /// <param name="material">A revision-one material from the strict source parser.</param>
    /// <param name="polygon">The strict source polygon using this material.</param>
    /// <param name="texture">The caller-resolved image occurrence and sampling, or null for absent/unresolved images.</param>
    /// <param name="materialIndex">The output material target for original native state.</param>
    /// <param name="cancellationToken">Cancels before work and between bounded trailer segments.</param>
    /// <returns>The source-bearing material, exact bounded metadata and limitations.</returns>
    /// <exception cref="ArgumentException">A required strict source record is absent or a supplied binding contradicts the source.</exception>
    /// <exception cref="NotSupportedException">A revision, material type, render flag or nonfinite alpha has no admitted interpretation.</exception>
    /// <remarks>Cache variants by the exact material occurrence plus TwoSidedFlag, PriorityKey, both sorting float
    /// bit patterns and SortReferencePoint. The caller separately preserves polygon editor state and material links.</remarks>
    public static OmtModelMaterialResult Build(OmMaterial material, OmPolygon polygon, SceneTextureBinding? texture,
        int materialIndex, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(polygon);
        ArgumentOutOfRangeException.ThrowIfNegative(materialIndex);
        cancellationToken.ThrowIfCancellationRequested();
        var source = material.Source ?? throw new ArgumentException("A strict original material is required.", nameof(material));
        var raster = polygon.Source ?? throw new ArgumentException("A strict original polygon is required.", nameof(polygon));
        Validate(material, source, polygon, raster, texture);

        List<SceneDiagnostic> diagnostics =
        [
            Diagnostic("awt.omt.material.render-state-undeclared",
                "OMT material fields do not establish blend, alpha-test or depth state. These remain undeclared; opacity and texture pixels do not infer them."),
            Diagnostic("awt.omt.material.color-interpretation",
                "Unsigned 16-bit color words are normalized by 65535 without a transfer-function conversion. Their source color-space behavior has not been verified; exact words remain native metadata."),
            Diagnostic("awt.omt.material.flags-unrepresented",
                "Original no-fog, Gouraud and shaded declarations are retained. Shared material state does not reproduce per-material fog or the source lighting interpolation behavior.")
        ];
        if (material.MaterialType != 0)
            diagnostics.Add(Diagnostic("awt.omt.material.lighting-projection",
                "The declared lit material uses a limited Lambert projection. Original ambient, specular and emission factors remain available; the source fixed-function lighting response has not been verified."));
        if (HasSorting(raster))
            diagnostics.Add(Diagnostic("awt.omt.material.sorting-unrepresented",
                "Authored priority or sorting corrections are nonzero. Their exact fields remain native metadata; no draw order or sorting calculation is fabricated."));

        var opacity = 1f - source.InverseAlpha;
        if (opacity is < 0 or > 1)
            diagnostics.Add(Diagnostic("awt.omt.material.opacity-summary",
                "Original inverse opacity is outside the portable unit range. The finite source value remains unchanged; Shared may clamp only its derived portable summary."));
        var layers = TextureLayers(texture);
        if (texture is not null)
            diagnostics.Add(Diagnostic("awt.omt.material.texture-combiner-assumption",
                "The existing OMT preview convention replaces diffuse RGB with sampled texture RGB and multiplies texture alpha by material opacity. This is an explicit projection assumption; original diffuse words remain retained."));
        else if (source.TextureLink is { FilledFlag: not 0 })
            diagnostics.Add(Diagnostic("awt.omt.material.texture-unresolved",
                "An authored texture link has no supplied image occurrence. The caller must report missing or ambiguous resolution; this projection cannot reproduce that texture."));

        var declaration = new SceneMaterialSource(new Vector4(source.Diffuse.Normalize(), opacity),
            unlit: material.MaterialType == 0, SceneLightingModel.Lambert, layers,
            ambientColor: source.Ambient?.Normalize(), specularColor: source.Specular?.Normalize(),
            emissiveColor: source.Emission?.Normalize());
        var state = new SceneRenderState(cull: polygon.TwoSided ? SceneCullMode.None : SceneCullMode.Back,
            frontFace: SceneFaceWinding.Clockwise);
        var projected = SceneMaterial.FromSource(material.Name, declaration, state);
        var native = CaptureNative(material, source, raster, materialIndex, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new OmtModelMaterialResult(projected, native, diagnostics);
    }

    /// <summary>Rejects source fields whose interpretation cannot enter the typed projection without substitution.</summary>
    /// <param name="material">The strict material and its declared layout.</param>
    /// <param name="source">The exact fields retained by the source parser.</param>
    /// <param name="polygon">The polygon's compatible two-sided interpretation.</param>
    /// <param name="raster">The polygon's original rendering declarations.</param>
    /// <param name="texture">The resolved binding, when supplied by the caller.</param>
    private static void Validate(OmMaterial material, OmMaterialSource source, OmPolygon polygon,
        OmPolygonSourceMetadata raster, SceneTextureBinding? texture)
    {
        if (material.Version != 1 || material.MaterialType is < 0 or > 2)
            throw new NotSupportedException("Only source OMT material revision one and types zero through two are supported.");
        if (!float.IsFinite(source.InverseAlpha))
            throw new NotSupportedException("Nonfinite original OMT inverse alpha cannot enter the finite Shared material contract.");
        RequireBoolean(source.NoFogFlag, "noFog");
        RequireBoolean(raster.TwoSidedFlag, "twoSided");
        if (polygon.TwoSided != (raster.TwoSidedFlag != 0))
            throw new ArgumentException("The polygon's two-sided summary disagrees with its original flag.", nameof(polygon));
        if (source.GouraudFlag is { } gouraud) RequireBoolean(gouraud, "gouraud");
        if (source.ShadedFlag is { } shaded) RequireBoolean(shaded, "shaded");
        if (source.ContainFlag is { } contain) RequireBoolean(contain, "contain");
        var lit = material.MaterialType != 0;
        if (source.Emission.HasValue != lit || source.Specular.HasValue != lit || source.Ambient.HasValue != lit ||
            source.GouraudFlag.HasValue != lit || source.ShadedFlag.HasValue != (material.MaterialType == 2) ||
            source.ContainFlag.HasValue != (material.MaterialType == 2))
            throw new ArgumentException("Original material field presence disagrees with its declared type.", nameof(material));
        if (texture is not null && source.TextureLink is not { FilledFlag: not 0 })
            throw new ArgumentException("A supplied texture requires a filled original material texture link.", nameof(texture));
        if (source.PayloadLength > OmMaterialFile.MaximumSourcePayloadBytes)
            throw new ArgumentException("The retained source material exceeds its parser budget.", nameof(material));
    }

    /// <summary>Rejects unknown bits rather than treating every nonzero render-affecting value as verified true.</summary>
    /// <param name="flag">The original unsigned field.</param>
    /// <param name="name">The source field name included in a diagnostic.</param>
    private static void RequireBoolean(ushort flag, string name)
    {
        if (flag > 1) throw new NotSupportedException($"OMT material rendering field {name} has unsupported noncanonical value {flag}.");
    }

    /// <summary>Builds the explicitly limited legacy preview texture convention as an owned source layer program.</summary>
    /// <param name="texture">The already-resolved borrowed binding; no pixels are read.</param>
    /// <returns>No layer for an absent image, otherwise RGB replacement and alpha multiplication.</returns>
    private static SceneTextureLayer[] TextureLayers(SceneTextureBinding? texture)
    {
        if (texture is not { } binding) return [];
        var replace = new SceneBlendEquation(SceneBlendTerm.One, SceneBlendTerm.Zero, clamp: false);
        var multiply = new SceneBlendEquation(
            new SceneBlendTerm(Vector4.Zero, Vector4.One, SceneBlendInput.DestinationColor), SceneBlendTerm.Zero, clamp: false);
        return [new(SceneTextureLayerRole.BaseColor, binding, SceneTextureSwizzle.Identity,
            replace, multiply, Vector4.One, Vector4.One)];
    }

    /// <summary>Tests whether any authored sort declaration needs an explicit unrepresented-behavior diagnostic.</summary>
    /// <param name="source">The original polygon rendering fields.</param>
    /// <returns>True for nonzero priorities, reference selectors or corrections, including nonfinite original corrections.</returns>
    private static bool HasSorting(OmPolygonSourceMetadata source) => source.PriorityKey != 0 ||
        source.CorrectSorting != 0 || source.BackCorrectSorting != 0 || source.SortReferencePoint != 0;

    /// <summary>Stores exact original words and rendering declarations independently of the portable summary.</summary>
    /// <param name="material">The source layout version and type.</param>
    /// <param name="source">The exact material fields and complete bounded trailer.</param>
    /// <param name="raster">The polygon fields which determine this material variant.</param>
    /// <param name="materialIndex">The target document material index.</param>
    /// <param name="cancellationToken">Cancels between bounded metadata segments.</param>
    /// <returns>One numeric metadata row and enough ordered segments to preserve the complete trailer.</returns>
    private static List<SceneNativeState> CaptureNative(OmMaterial material, OmMaterialSource source,
        OmPolygonSourceMetadata raster, int materialIndex, CancellationToken cancellationToken)
    {
        var target = new SceneElementRef(SceneElementKind.Material, materialIndex);
        var data = new JsonObject
        {
            ["version"] = material.Version,
            ["materialType"] = material.MaterialType,
            ["inverseAlphaBits"] = source.InverseAlphaBits,
            ["diffuseU16"] = Rgb(source.Diffuse),
            ["emissionU16"] = Rgb(source.Emission),
            ["specularU16"] = Rgb(source.Specular),
            ["ambientU16"] = Rgb(source.Ambient),
            ["noFogFlag"] = source.NoFogFlag,
            ["gouraudFlag"] = source.GouraudFlag,
            ["shadedFlag"] = source.ShadedFlag,
            ["containFlag"] = source.ContainFlag,
            ["textureLink"] = Link(source.TextureLink),
            ["twoSidedFlag"] = raster.TwoSidedFlag,
            ["priorityKey"] = raster.PriorityKey,
            ["correctSortingBits"] = Bits(raster.CorrectSorting),
            ["backCorrectSortingBits"] = Bits(raster.BackCorrectSorting),
            ["sortReferencePoint"] = raster.SortReferencePoint,
            ["fieldsBytesConsumed"] = source.FieldsBytesConsumed,
            ["payloadLength"] = source.PayloadLength,
            ["trailerLength"] = source.Trailer.Length,
            ["projection"] = "Declared flat/lit types; lit Lambert assumption; texture RGB replacement with opacity multiplication; fog/interpolation/sorting unrepresented."
        };
        List<SceneNativeState> rows = [new(target, "awt.omt.material", 1, data.ToJsonString())];
        for (var offset = 0; offset < source.Trailer.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var length = Math.Min(TrailerSegmentBytes, source.Trailer.Length - offset);
            var segment = new JsonObject
            {
                ["offset"] = offset,
                ["length"] = length,
                ["encoding"] = "base64",
                ["bytes"] = Convert.ToBase64String(source.Trailer.Span.Slice(offset, length))
            };
            rows.Add(new(target, "awt.omt.material.trailer", 1, segment.ToJsonString()));
            offset += length;
        }
        return rows;
    }

    /// <summary>Writes exact color words through explicit primitive JSON nodes compatible with trimmed serialization.</summary>
    /// <param name="value">The original unsigned color, or an absent source field.</param>
    /// <returns>A three-element numeric array, or null when the source field was absent.</returns>
    private static JsonArray? Rgb(OmMaterialRgb16? value) => value is { } color
        ? new JsonArray(JsonValue.Create(color.Red), JsonValue.Create(color.Green), JsonValue.Create(color.Blue)) : null;

    /// <summary>Preserves an opaque link without converting a signed ID into an index or guessing its type.</summary>
    /// <param name="link">The exact source link, or no declared link.</param>
    /// <returns>Original flag, type and ID fields, or null.</returns>
    private static JsonObject? Link(OmStreamLinkSource? link) => link is null ? null : new JsonObject
    {
        ["filledFlag"] = link.FilledFlag,
        ["chunkTypeCode"] = link.ChunkTypeCode,
        ["chunkId"] = link.ChunkId
    };

    /// <summary>Retains original float bits even for nonfinite native sorting corrections.</summary>
    /// <param name="value">The original source float.</param>
    /// <returns>The unsigned IEEE 754 word.</returns>
    private static uint Bits(float value) => unchecked((uint)BitConverter.SingleToInt32Bits(value));

    /// <summary>Creates an invariant machine diagnostic with its current unlocalized source-interpretation explanation.</summary>
    /// <param name="code">The stable application-specific diagnostic identifier.</param>
    /// <param name="text">The explicit current limitation.</param>
    /// <returns>A diagnostic which does not claim rendered or exported fidelity.</returns>
    private static SceneDiagnostic Diagnostic(string code, string text) => new(code, DocumentText.Raw(text));
}
