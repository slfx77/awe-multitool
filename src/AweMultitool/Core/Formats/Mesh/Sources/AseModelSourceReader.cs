// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Ase;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Catalog;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Reads ASE 200 directly into Shared source state, preserving original geometry and borrowed source ownership.</summary>
public sealed class AseModelSourceReader : IModelSourceReader, IModelSourceFormatMetadataProvider
{
    /// <summary>The source-text allocation ceiling; larger files fail explicitly without partial models.</summary>
    public const int MaximumSourceBytes = 64 * 1024 * 1024;
    private static readonly UTF8Encoding TextEncoding = new(false, true);
    /// <inheritdoc />
    public string FormatId => "awt.ase";
    /// <inheritdoc />
    public bool SupportsInspectionWithoutPixelDecoding => true;

    /// <summary>The registered reader's exact revision coverage and unresolved physical-unit policy.</summary>
    public ModelSourceFormatMetadata FormatMetadata => AweModelFormatMetadata.Ase;

    /// <summary>Recognizes ASE from the ASCII signature and revision, independent of its filename.</summary>
    public ModelProbeResult Probe(ModelSourceCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var bytes = candidate.Content;
        var start = bytes.StartsWith(new byte[] { 239, 187, 191 }) ? 3 : 0;
        while (start < bytes.Length && bytes[start] is 9 or 10 or 13 or 32) start++;
        ReadOnlySpan<byte> signature = "*3DSMAX_ASCIIEXPORT"u8;
        if (!bytes[start..].StartsWith(signature)) return ModelProbeResult.NotAModel;
        var index = start + signature.Length;
        var separated = index < bytes.Length && bytes[index] is 9 or 10 or 13 or 32;
        while (index < bytes.Length && bytes[index] is 9 or 10 or 13 or 32) index++;
        var end = index;
        while (end < bytes.Length && bytes[end] is >= 48 and <= 57) end++;
        var terminated = end < bytes.Length ? bytes[end] is 9 or 10 or 13 or 32 : candidate.IsComplete;
        var supported = separated && terminated && bytes[index..end].SequenceEqual("200"u8);
        return new ModelProbeResult(supported ? ModelProbeKind.Supported : ModelProbeKind.Unsupported,
            ModelProbeConfidence.Confirmed, new ModelProbeEvidence(start, Math.Max(signature.Length, end - start),
                "ASE ASCII export signature and revision token"), supported ? null : "Only complete ASE revision 200 headers are supported.");
    }

    /// <summary>Reads once, inventories syntax independently, resolves encoded companions and constructs exact source geometry.</summary>
    public ModelReadResult Read(ModelSourceItem item, ModelReadContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(context);
        GrannyModelSourceOptions.RejectForOtherFormat(context);
        if (item.Reference != context.Item.Reference || !ReferenceEquals(item.Source, context.Item.Source))
            throw new ArgumentException("The reader and context must borrow the same source occurrence.", nameof(item));
        if (context.CacheScope is not AseModelReadCache cache)
            throw new ArgumentException("ASE reading requires a fresh AseModelReadCache.", nameof(context));
        if (context.AppOptions.ContainsKey(OmtModelSelection.OptionName))
            throw new ArgumentException("--omt-shape-ordinal applies only to OMT container inputs.", nameof(context));
        var units = AseModelUnits.Resolve(context);
        var bytes = ReadBytes(context.Input, MaximumSourceBytes, cancellationToken);
        string text;
        try { text = TextEncoding.GetString(bytes); }
        catch (DecoderFallbackException exception)
        { throw new NotSupportedException("ASE source must use ASCII or valid UTF-8; legacy code pages require an explicit decoder adapter.", exception); }
        if (text.StartsWith('\uFEFF')) text = text[1..];
        var census = AseSourceCensus.Scan(text, cancellationToken);
        var scene = AseParser.ParseStrict(text, Path.GetFileNameWithoutExtension(item.Reference.Path),
            item.Reference.Path, cancellationToken);
        var frameRate = AseSourceCensus.FindAuthoredFrameRate(census, cancellationToken);
        var timing = frameRate is null ? null : new SceneAnimationTiming(framesPerSecond: scene.FrameSpeed,
            provenance: SceneValueProvenance.Authored, evidence: string.Create(CultureInfo.InvariantCulture,
                $"ASE *SCENE/*SCENE_FRAMESPEED declared by {frameRate.Identity} at character {frameRate.Offset}."));
        AseModelDonorResolution? donor = null;
        if (!scene.Objects.Any(obj => obj.Frames.Count > 0 && obj.Frames[0].TexCoords.Length > 0))
            donor = AseModelDonorResolver.ResolveAsync(scene, context, cancellationToken).AsTask().GetAwaiter().GetResult();
        var textures = new AseModelTextures(context, cache, cancellationToken);
        // Resolve before the builder snapshots image collections, including materials on empty source objects.
        ResolveMaterials(scene.Materials, textures, cancellationToken);
        var result = AseModelDocumentBuilder.Build(scene, units, timing, textures.Resolve, textures.Images,
            [new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.Repeat)], cancellationToken);
        var original = result.Document;
        var native = original.NativeStates.Concat(AseSourceCensus.RetainMetadata(census, cancellationToken)).ToList();
        if (donor is not null) native.Add(DonorMetadata(donor));
        if (context.NativeDetail == ModelNativeDetail.Full)
            native.Add(new SceneNativeState(new(SceneElementKind.Document), "awt.ase.raw", 1, "{}",
                new SceneSourceLocation(item.Reference.SourceId, assetReference: item.Reference), bytes));
        var document = new ModelDocument(FormatId, original.Name, original.Scenes, original.Nodes, original.Meshes,
            original.Materials, original.Images, original.Samplers, original.Animations, original.DefaultSceneIndex,
            sourceIdentity: item.Reference.ToString(), extrasJson: original.ExtrasJson, skins: original.Skins,
            diagnostics: Diagnostics(original, donor),
            units: units, sourceBasis: original.SourceBasis, nativeStates: native, layerSets: original.LayerSets,
            palettes: original.Palettes, cameras: original.Cameras)
        { SourceProvenance = new SceneSourceProvenance(item.Reference.Path, Convert.ToHexStringLower(SHA256.HashData(bytes))) };
        var typedTimingIdentity = original.Animations.Count > 0 ? frameRate?.Identity : null;
        var coverage = new ModelSourceCoverage(item.Reference,
            "Independent whole-text keyword and block scan before strict ASE parsing; original tag ordinals include every unknown field.",
            census.Select(field => new ModelSourceElement(field.Identity, field.Tag)),
            census.Select(field =>
            {
                var typed = field.Typed || field.Identity == typedTimingIdentity;
                return new ModelSourceClassification(field.Identity,
                    typed ? ModelSourceCoverageKind.Typed : ModelSourceCoverageKind.NativeOnly,
                    typed ? null : "Immediate source values, block parent and ordinal retained in awt.ase.field native metadata.");
            }),
            cancellationToken);
        return new ModelReadResult(document, coverage);
    }

    /// <summary>Retains the independently resolved donor identity while keeping original typed geometry authoritative.</summary>
    private static SceneNativeState DonorMetadata(AseModelDonorResolution donor) =>
        new(new(SceneElementKind.Document), "awt.ase.donor-surface", 1, new JsonObject
        {
            ["status"] = donor.Status.ToString(), ["reason"] = donor.Reason,
            ["sourceId"] = donor.DonorReference?.SourceId, ["path"] = donor.DonorReference?.Path,
            ["occurrence"] = donor.DonorReference?.OccurrenceId, ["sha256"] = donor.DonorProvenance?.Sha256,
            ["geometryReconstructed"] = false,
            ["policy"] = "Original typed geometry is retained; the donor is a separately identified derived-surface suggestion."
        }.ToJsonString());

    /// <summary>Exposes original-source interpretation limits and actual companion resolution without claiming reconstruction.</summary>
    private static IEnumerable<SceneDiagnostic> Diagnostics(Slfx77.Multitool.Core.Models.ModelDocument original,
        AseModelDonorResolution? donor)
    {
        foreach (var diagnostic in original.Diagnostics) yield return diagnostic;
        yield return new SceneDiagnostic("awt.ase.interpretation-limits", DocumentText.Raw(
            "Original ASE geometry and declarations are retained. Unlit diffuse, repeat sampling and linear frame interpolation are preview assumptions. Uninterpreted declarations do not imply rendered support; donor reconstruction is not performed."));
        if (donor is not null)
            yield return new SceneDiagnostic("awt.ase.donor-surface", DocumentText.Raw(
                $"Donor surface: {donor.Status}. {donor.Reason} Donor: {donor.DonorReference?.Path ?? "none"}. Original source geometry has not been repaired."));
    }

    /// <summary>Resolves each ordered material tree through the shared retained-source resolver, without decoding image pixels.</summary>
    private static void ResolveMaterials(IEnumerable<AseMaterial> materials, AseModelTextures textures, CancellationToken cancellationToken)
    {
        foreach (var material in materials)
        {
            cancellationToken.ThrowIfCancellationRequested();
            textures.Resolve(material);
            ResolveMaterials(material.SubMaterials, textures, cancellationToken);
        }
    }

    /// <summary>Copies at most the declared budget and leaves the borrowed stream open on every outcome.</summary>
    internal static byte[] ReadBytes(Stream input, int maximumBytes, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[65536];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = input.Read(buffer, 0, Math.Min(buffer.Length, checked(maximumBytes - (int)output.Length + 1)));
            if (count == 0) break;
            if (output.Length + count > maximumBytes) throw new NotSupportedException("ASE input or encoded companion exceeds its retained-byte budget.");
            output.Write(buffer, 0, count);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return output.ToArray();
    }
}
