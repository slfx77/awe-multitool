// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Composition;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Combines a BFBB base actor with one explicitly selected outfit through the proven source-inverse and base-world binding path.</summary>
/// <remarks>The original engine keeps the base and replaces a separate outfit instance. This adapter never searches
/// for outfits or guesses startup state. Inputs are borrowed immutable owned scenes, not streams or source leases;
/// output shares immutable resources through the existing composer. No ownership transfer or disposal is implied.
/// Name aliases requiring repeated destination palette slots and independent outfit clips remain explicit limitations.</remarks>
internal static class BfbbOutfitAppearance
{
    private const string MetadataKey = "aweBfbbOutfitBinding";

    /// <summary>Publishes the original base and exactly one authored outfit, mapping the outfit palette to base joints.</summary>
    /// <param name="name">The presentation label; never used to resolve meshes or bones.</param>
    /// <param name="selectionIdentity">Exact script/state selection identity supplied by the application, including source occurrence.</param>
    /// <param name="baseModel">The original standalone native Granny 2 actor, including its complete source clips.</param>
    /// <param name="outfitModel">The explicitly chosen standalone native Granny 2 outfit with no independent clips.</param>
    /// <param name="cancellationToken">Cancels bounded composition, matching and publication.</param>
    /// <returns>An immutable appearance retaining both source scopes and original outfit palette order/inverse binds.</returns>
    /// <exception cref="NotSupportedException">A source is composed, lacks a complete unambiguous rig, or requires unsupported palette aliasing.</exception>
    /// <exception cref="InvalidDataException">An input fails the existing shared structural validation.</exception>
    /// <exception cref="OperationCanceledException">Cancellation prevents publication and leaves both sources unchanged.</exception>
    /// <remarks>Each call starts from the original base; passing an earlier result as a source is refused. All source
    /// nodes remain for inspection, but only the base joints drive the outfit skin. Work is bounded by the existing
    /// composer; matching and dependency repair add O(N + B + L) time/storage for N nodes, B bones and L authored
    /// name characters, plus bounded JSON metadata. Component scenes include the base rig dependencies after retargeting.</remarks>
    internal static ModelDocument Compose(string name, string selectionIdentity, ModelDocument baseModel,
        ModelDocument outfitModel, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(selectionIdentity);
        ArgumentNullException.ThrowIfNull(baseModel);
        ArgumentNullException.ThrowIfNull(outfitModel);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateStandalone(baseModel);
        ValidateStandalone(outfitModel);
        if (outfitModel.Animations.Count != 0)
            throw Unsupported("Independent outfit clips are not qualified; no clip is discarded or rebound by name.");
        if (!SameCoordinates(baseModel, outfitModel))
            throw Unsupported("Base and outfit coordinate declarations differ; no placement conversion is inferred.");
        var combined = ModelSceneComposer.Compose(name,
            [new ModelScenePlacement("base", baseModel, Matrix4x4.Identity),
                new ModelScenePlacement("outfit", outfitModel, Matrix4x4.Identity)],
            baseModel.Units ?? SceneUnits.Unknown, baseModel.SourceBasis, selectionIdentity, cancellationToken);
        var baseSkin = baseModel.Skins[0];
        var outfitSkin = outfitModel.Skins[0];
        var baseNames = Names(baseSkin, cancellationToken);
        var outfitNames = Names(outfitSkin, cancellationToken);
        var byName = new Dictionary<string, int>(baseNames.Length, StringComparer.Ordinal);
        for (var index = 0; index < baseNames.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byName.Add(AsciiFold(baseNames[index]), index);
        }
        var mapped = new int[outfitNames.Length];
        for (var index = 0; index < outfitNames.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!byName.TryGetValue(AsciiFold(outfitNames[index]), out var target))
                throw Unsupported($"Outfit bone '{outfitNames[index]}' requires the engine bone-zero fallback; repeated destination palette slots are not yet represented.");
            mapped[index] = baseSkin.JointNodeIndices[target];
        }
        foreach (var node in outfitModel.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node.MeshIndex is not null && node.SkinIndex != 0 && node.RigidSkinBinding?.SkinIndex != 0)
                throw Unsupported("An outfit mesh lacks the selected skin or rigid binding; no attachment is guessed.");
        }
        var result = combined.Document;
        var baseMap = combined.Placements[0];
        var outfitMap = combined.Placements[1];
        var baseJoints = mapped.Select(index => baseMap.NodeOffset + index).ToArray();
        var skins = result.Skins.ToArray();
        skins[outfitMap.SkinOffset] = new SceneSkin(outfitSkin.Name,
            baseJoints, outfitSkin.InverseBindMatrices,
            baseSkin.SkeletonRootNodeIndex is { } root ? baseMap.NodeOffset + root : null,
            outfitSkin.ExtrasJson)
        { BindMode = outfitSkin.BindMode };
        var graph = BfbbOutfitGraph.Repair(result, baseMap, outfitMap, baseJoints, cancellationToken);
        var extras = JsonNode.Parse(result.ExtrasJson!)!.AsObject();
        extras.Add(MetadataKey, new JsonObject
        {
            ["version"] = 1,
            ["selectionIdentity"] = selectionIdentity,
            ["baseSource"] = baseModel.SourceIdentity,
            ["outfitSource"] = outfitModel.SourceIdentity,
            ["policy"] = "ascii-authored-name-map-source-inverse-times-base-world",
            ["evidence"] = "BFBB PC sb3.exe 78090f8c9a5408e40a12c5d9256c12688e2c6fd25b42bf4cc9e1e5d116628a07: 0x45F1A0 / 0x45E0E0 / 0x45E2E0; Granny2 befa33fb43f03c6d0b9cbb302bfd7eb7efa2ba8ec682f75f63ac5cd03653570d: 0x1001A590 / 0x1001A6D0 / 0x10021080"
        });
        var document = new ModelDocument("awt.bfbb.appearance", name, graph.Scenes, graph.Nodes, result.Meshes,
            result.Materials, result.Images, result.Samplers, result.Animations, result.DefaultSceneIndex,
            selectionIdentity, extras.ToJsonString(), skins,
            result.Diagnostics.Concat([new SceneDiagnostic("awt.bfbb.explicit-outfit", DocumentText.Raw(
                "One explicitly selected outfit retains its source inverse binds and uses the base actor joint worlds through the proven ASCII bone-name lookup. Bone-zero/duplicate destination aliases, independent outfit clips, default selection and full native deformation parity remain open."))]),
            result.Units, result.SourceBasis, result.NativeStates, result.LayerSets, result.Palettes, result.Cameras)
        { ReflectedFaces = result.ReflectedFaces, SourceProvenance = result.SourceProvenance };
        SceneValidation.ValidateStructure(document, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return document;
    }

    /// <summary>Admits only one original native rig and refuses previously combined appearances by structured identity.</summary>
    private static void ValidateStandalone(ModelDocument model)
    {
        if (model.SourceFormat is not ("Granny2" or "awt.gr2") || model.Skins.Count != 1 || model.Scenes.Count != 1 ||
            model.Skins[0].BindMode != SceneSkinBindMode.InverseBind || string.IsNullOrWhiteSpace(model.SourceIdentity))
            throw Unsupported("A source must be one standalone, identified native Granny 2 rig and scene.");
        if (model.ExtrasJson is { } extras)
        {
            using var json = JsonDocument.Parse(extras);
            if (json.RootElement.TryGetProperty(MetadataKey, out _) || json.RootElement.TryGetProperty("multitoolComposition", out _))
                throw Unsupported("A prior composed appearance cannot be reused as the original base or outfit.");
        }
    }

    /// <summary>Reads complete authored names from the existing producer metadata, rejecting ambiguous declarations.</summary>
    private static string[] Names(SceneSkin skin, CancellationToken token)
    {
        using var json = JsonDocument.Parse(skin.ExtrasJson ?? "{}");
        JsonElement names = default;
        var declarations = 0;
        foreach (var property in json.RootElement.EnumerateObject())
        {
            token.ThrowIfCancellationRequested();
            if (!property.NameEquals("aweJointNames")) continue;
            names = property.Value;
            declarations++;
        }
        if (declarations != 1 || names.ValueKind != JsonValueKind.Array ||
            names.GetArrayLength() != skin.JointNodeIndices.Count || names.GetArrayLength() == 0)
            throw Unsupported("A skin lacks complete original aweJointNames metadata.");
        var result = new string[names.GetArrayLength()];
        var unique = new HashSet<string>(StringComparer.Ordinal);
        var asciiUnique = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < result.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var value = names[index];
            if (value.ValueKind != JsonValueKind.String || value.GetString() is not { } name ||
                string.IsNullOrWhiteSpace(name) || !unique.Add(name))
                throw Unsupported("Authored bone names must be present, exact and unique; no fallback is inferred.");
            if (!asciiUnique.Add(AsciiFold(name)))
                throw Unsupported("Authored bone names collide under engine ASCII case folding; first-match selection is not qualified.");
            result[index] = name;
        }
        return result;
    }

    /// <summary>Folds only engine ASCII A..Z; Unicode case equivalence is not substituted.</summary>
    private static string AsciiFold(string value) => string.Create(value.Length, value, static (destination, source) =>
    {
        for (var index = 0; index < source.Length; index++)
        {
            var character = source[index];
            destination[index] = character is >= 'A' and <= 'Z' ? (char)(character + ('a' - 'A')) : character;
        }
    });
    /// <summary>Requires equal coordinate declarations while retaining their separate original evidence in composition metadata.</summary>
    private static bool SameCoordinates(ModelDocument left, ModelDocument right) =>
        Equals(left.Units?.MetersPerUnit, right.Units?.MetersPerUnit) &&
        Equals(left.SourceBasis?.Up, right.SourceBasis?.Up) && Equals(left.SourceBasis?.Forward, right.SourceBasis?.Forward) &&
        Equals(left.SourceBasis?.Right, right.SourceBasis?.Right) && left.SourceBasis?.Handedness == right.SourceBasis?.Handedness &&
        left.SourceBasis?.NormalizedByReader == right.SourceBasis?.NormalizedByReader;

    /// <summary>Returns an explicit adapter refusal without substituting a guessed binding or partial appearance.</summary>
    private static NotSupportedException Unsupported(string message) => new("BFBB explicit outfit: " + message);
}
