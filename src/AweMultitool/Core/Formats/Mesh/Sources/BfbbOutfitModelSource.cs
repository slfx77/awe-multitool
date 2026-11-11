// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Prepares an explicit BFBB outfit through the existing retained-source Granny reader and operation lifetime.</summary>
internal static class BfbbOutfitModelSource
{
    /// <summary>Rejects orphan occurrence IDs and empty choices before model payload preparation.</summary>
    internal static void ValidateOptions(ModelReadContext context)
    {
        var selected = context.AppOptions.TryGetValue(GrannyModelSourceOptions.BfbbOutfitSourceOption, out var path);
        if (!selected && context.AppOptions.ContainsKey(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption))
            throw new ArgumentException("bfbb-outfit-occurrence requires bfbb-outfit-source.", nameof(context));
        if (selected) ArgumentException.ThrowIfNullOrWhiteSpace(path);
    }

    /// <summary>Rejects explicit outfit options on readers that cannot implement the verified Granny 2 actor-binding subset.</summary>
    internal static void RejectForOtherFormat(ModelReadContext context)
    {
        if (context.AppOptions.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption) ||
            context.AppOptions.ContainsKey(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption))
            throw new ArgumentException("BFBB outfit options apply only to explicitly selected Granny 2 actor inputs.", nameof(context));
    }

    /// <summary>Reads one selected outfit occurrence, retains its independent coverage, and composes it with the completed base.</summary>
    /// <param name="baseRead">The existing completed base read, including its original independent coverage.</param>
    /// <param name="context">Borrowed source/resolver and parent-operation cache, retained until all companion retirement succeeds.</param>
    /// <param name="token">Cancellation propagated to exact occurrence resolution, child reading, composition and publication.</param>
    /// <returns>The base result unchanged when omitted, otherwise the appearance plus unchanged base-source coverage.</returns>
    /// <exception cref="InvalidDataException">The exact selection is missing, ambiguous, or aliases the base occurrence.</exception>
    /// <exception cref="NotSupportedException">The current reader cache or strict appearance binding is unsupported.</exception>
    /// <remarks>The child uses the existing ModelReadLifetime and a fresh existing cache. The parent cache retains
    /// that lifetime through failed cleanup and exposes retry through the normal operation result. No source owner,
    /// browser session, filesystem path authority, separate job or new decoding implementation is created.</remarks>
    internal static ModelReadResult Apply(ModelReadResult baseRead, ModelReadContext context, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var outfit = GrannyModelSourceOptions.ResolveCompanion(context,
            GrannyModelSourceOptions.BfbbOutfitSourceOption, GrannyModelSourceOptions.BfbbOutfitOccurrenceOption,
            "BFBB outfit", token);
        if (outfit is null) return baseRead;
        if (ReferenceEquals(outfit.Source, context.Item.Source) && outfit.Reference == context.Item.Reference)
            throw new InvalidDataException("An explicit BFBB outfit cannot be the base model occurrence.");
        if (context.CacheScope is not AseModelReadCache parent)
            throw new NotSupportedException("An explicit BFBB outfit requires the existing source-owned model read cache.");
        var childOptions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in context.AppOptions)
        {
            token.ThrowIfCancellationRequested();
            // The base owns its selected animation. The outfit contributes its rest-bound meshes only.
            if (!GrannyModelSourceOptions.IsOption(key)) childOptions.Add(key, value);
        }
        var lifetime = parent.CreateCompanionRead();
#pragma warning disable CA2000 // The parent companion-read lifetime retains this cache before resource acquisition and retires it after the child reader, including failures.
        var cache = new AseModelReadCache(parent.PreviewMemoryPlan);
#pragma warning restore CA2000
        // Parent-cache retirement closes this child after reader/consumer work, including every failure path.
        var child = lifetime.ReadAsync(outfit, new Gr2ModelSourceReader(), () => cache,
            candidate => ReferenceEquals(candidate, cache), context.NativeDetail, childOptions,
            context.CompanionResolver, context.Purpose, token).GetAwaiter().GetResult();
        token.ThrowIfCancellationRequested();
        // AssetReference.ToString is diagnostic text and can collide when an authored path contains its labels.
        // Capture structured fields so path-only and exact-occurrence choices remain distinct appearance identities.
        var selected = "explicit-bfbb-outfit:" + SceneJson.Serialize(new JsonObject
        {
            ["version"] = 1,
            ["baseSource"] = context.Item.Reference.SourceId,
            ["basePath"] = context.Item.Reference.Path,
            ["baseOccurrence"] = context.Item.Reference.OccurrenceId,
            ["outfitSource"] = outfit.Reference.SourceId,
            ["outfitPath"] = outfit.Reference.Path,
            ["outfitOccurrence"] = outfit.Reference.OccurrenceId
        });
        var appearance = BfbbOutfitAppearance.Compose(baseRead.Document.Name, selected,
            baseRead.Document, WithCoverage(child, token), token);
        return new ModelReadResult(appearance, baseRead.Coverage);
    }

    /// <summary>Retains the outfit's independent denominator and dispositions in its own composed native source scope.</summary>
    /// <remarks>This sidecar is source evidence, not writer fidelity or a replacement for the base result's coverage.</remarks>
    private static ModelDocument WithCoverage(ModelReadResult read, CancellationToken token)
    {
        var coverage = read.Coverage;
        var state = new SceneNativeState(new(SceneElementKind.Document), "awt.bfbb.outfit-coverage", 1,
            BfbbOutfitCoverage.Serialize(coverage, token),
            new SceneSourceLocation(coverage.Source.ToString(), assetReference: coverage.Source));
        var original = read.Document;
        token.ThrowIfCancellationRequested();
        return new ModelDocument(original.SourceFormat, original.Name, original.Scenes, original.Nodes, original.Meshes,
            original.Materials, original.Images, original.Samplers, original.Animations, original.DefaultSceneIndex,
            original.SourceIdentity, original.ExtrasJson, original.Skins, original.Diagnostics, original.Units,
            original.SourceBasis, original.NativeStates.Append(state), original.LayerSets, original.Palettes, original.Cameras)
            { ReflectedFaces = original.ReflectedFaces, SourceProvenance = original.SourceProvenance };
    }
}
