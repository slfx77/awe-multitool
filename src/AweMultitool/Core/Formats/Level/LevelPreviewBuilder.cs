using System.Globalization;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Level;

/// <summary>Prepares an explicit level scenario or individual OMT prop without creating viewer/export bytes.</summary>
internal static class LevelPreviewBuilder
{
    /// <summary>Prepares fresh native captures like native Levels while retaining existing web and copied-state identities.</summary>
    /// <param name="path">The original whole-level container.</param>
    /// <param name="scenario">The explicit entity population, or null for existing automatic discovery.</param>
    /// <param name="options">The captured collision, layer and story choices.</param>
    /// <param name="nativePreparation">Whether native admission will be attempted; false retains explicit web capture.</param>
    /// <param name="viewState">A copied state whose layer declaration identifies the composed source layout.</param>
    /// <param name="cancellationToken">Cancels source resolution and preparation before publication.</param>
    /// <returns>Owned source data with all composed clips, or the original legacy assembly for compatible replay.</returns>
    /// <remarks>Older copied states without layers address legacy node indices. Fresh native requests have no such
    /// index contract and use the same independently looping verified idles as native Levels.</remarks>
    internal static LevelPreviewResult PrepareCapture(string path, LevelScenario? scenario, LevelAssemblyOptions options,
        bool nativePreparation, SceneCaptureState? viewState, CancellationToken cancellationToken) =>
        viewState?.AnimationLayers is not null || nativePreparation && viewState is null
            ? PrepareComposed(path, scenario, null, options, cancellationToken: cancellationToken)
            : Prepare(path, scenario, null, options, cancellationToken);

    /// <summary>Prepares Shared level composition while reusing existing exact-prop selection and preparation.</summary>
    /// <param name="path">The selected retained-source container.</param>
    /// <param name="scenario">The explicit entity population, forbidden for individual props.</param>
    /// <param name="shapeId">One original prop ID, or null for a whole level or ordinal-only selection.</param>
    /// <param name="options">Existing layer, collision and story choices.</param>
    /// <param name="shapeOrdinal">The exact original directory position when selecting a prop.</param>
    /// <param name="cancellationToken">Cancels preparation before owned result publication.</param>
    /// <returns>Owned prepared content; whole levels include their composition mappings and simultaneous timeline.</returns>
    /// <remarks>Native Levels and layered capture replay use this route; legacy captures retain their original assembly identities.</remarks>
    internal static LevelPreviewResult PrepareComposed(string path, LevelScenario? scenario, int? shapeId,
        LevelAssemblyOptions options, int? shapeOrdinal = null, CancellationToken cancellationToken = default) =>
        shapeId is not null || shapeOrdinal is not null
            ? Prepare(path, scenario, shapeId, options, cancellationToken, shapeOrdinal)
            : LevelAssembler.Prepare(path, scenario, options, cancellationToken);

    /// <summary>Prepares exact props directly for native presentation while retaining the existing whole-level assembly path.</summary>
    /// <param name="path">The selected OMT container, opened only during preparation.</param>
    /// <param name="scenario">The explicit entity population; it cannot accompany a prop selection.</param>
    /// <param name="shapeId">The prop's chunk ID, or null for a whole level or an ordinal-only prop selection.</param>
    /// <param name="options">The caller's collision, layer and story choices.</param>
    /// <param name="cancellationToken">Cancels source reads, geometry preparation and result publication.</param>
    /// <param name="shapeOrdinal">The exact all-entry directory position, before filtering or sorting; an accompanying ID must agree.</param>
    /// <returns>Owned presentation data and counters; source handles close before return and output encoding remains deferred.</returns>
    /// <exception cref="ArgumentException">A prop also selects an entity scenario.</exception>
    /// <exception cref="InvalidDataException">The selected prop is absent, has another ID, or the ordinal is not a shape.</exception>
    /// <exception cref="InvalidOperationException">An ID-only selection matches multiple original shapes.</exception>
    /// <exception cref="OperationCanceledException">Preparation was canceled before publication.</exception>
    internal static LevelPreviewResult Prepare(string path, LevelScenario? scenario, int? shapeId,
        LevelAssemblyOptions options, CancellationToken cancellationToken, int? shapeOrdinal = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(options);
        if (shapeId is null && shapeOrdinal is null)
        {
            var assembled = Build(path, scenario, null, options, cancellationToken);
            return new LevelPreviewResult(new ModelPreviewPreparation(assembled.Document, frames: 1),
                assembled.EntityCount, assembled.SpriteCount, assembled.MeshCount,
                assembled.Document.Textures.Count, assembled.Warnings,
                scenario: assembled.Scenario, skyContainer: assembled.SkyContainer);
        }
        if (scenario is not null) throw new ArgumentException("A prop cannot also select a level scenario.", nameof(scenario));
        using var source = OmSceneSource.Open(path, cancellationToken: cancellationToken);
        var shape = SelectShape(source, shapeId, shapeOrdinal);
        var identity = string.Create(CultureInfo.InvariantCulture, $"{Path.GetFullPath(path)}/omt-shape:{source.GetOrdinal(shape)}");
        var scene = OmtModelAppearanceBuilder.BuildShape(source, shape, shape.Name, options.IncludeCollision,
            identity, cancellationToken);
        var preparation = ModelPreviewPreparation.FromScene(scene, 1, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new LevelPreviewResult(preparation, 0, 0, 1, scene.Images.Count, []);
    }

    /// <summary>Resolves an exact original occurrence or preserves the legacy rejection of ambiguous chunk IDs.</summary>
    /// <param name="source">The scoped source whose original directory remains available during preparation.</param>
    /// <param name="shapeId">An optional ID constraint; required when no ordinal is supplied.</param>
    /// <param name="shapeOrdinal">An optional all-entry position, including non-shape entries.</param>
    /// <returns>The source's original shape entry, never a copied or substituted occurrence.</returns>
    /// <exception cref="InvalidDataException">No shape satisfies the requested occurrence and ID.</exception>
    /// <exception cref="InvalidOperationException">An ID-only request matches multiple shapes.</exception>
    internal static ArchiveEntry SelectShape(OmSceneSource source, int? shapeId, int? shapeOrdinal)
    {
        if (shapeOrdinal is { } ordinal)
        {
            if ((uint)ordinal >= (uint)source.Entries.Count)
                throw new InvalidDataException($"OMT shape ordinal {ordinal} is absent from {Path.GetFileName(source.Path)}.");
            var entry = source.Entries[ordinal];
            if (entry.Directory != OmtFile.ShapeType || shapeId is { } expected && entry.Id != expected)
                throw new InvalidDataException($"OMT directory ordinal {ordinal} does not match the selected shape.");
            return entry;
        }
        return source.Entries.SingleOrDefault(entry => entry.Directory == OmtFile.ShapeType && entry.Id == shapeId) ??
            throw new InvalidDataException($"OMT shape {shapeId} is absent from {Path.GetFileName(source.Path)}.");
    }

    /// <summary>Runs the existing game builders under the caller's retained source lifetime.</summary>
    /// <param name="path">The selected OMT container.</param>
    /// <param name="scenario">The explicit entity population, or null for an independent container.</param>
    /// <param name="shapeId">One prop chunk, or null to assemble the level.</param>
    /// <param name="options">The caller's exact layer and story choices.</param>
    /// <param name="cancellationToken">Checked around each synchronous parser; the caller drains parsing before releasing its source.</param>
    /// <returns>Owned normalized geometry, images and assembly diagnostics.</returns>
    /// <exception cref="InvalidDataException">The selected shape is absent from its container.</exception>
    internal static LevelAssemblyResult Build(string path, LevelScenario? scenario, int? shapeId,
        LevelAssemblyOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LevelAssemblyResult result;
        if (shapeId is { } id)
        {
            if (scenario is not null) throw new ArgumentException("A prop cannot also select a level scenario.", nameof(scenario));
            using var source = OmSceneSource.Open(path, cancellationToken: cancellationToken);
            var shape = source.Entries.SingleOrDefault(entry =>
                entry.Directory == OmtFile.ShapeType && entry.Id == id) ??
                throw new InvalidDataException($"OMT shape {id} is absent from {Path.GetFileName(path)}.");
            result = new LevelAssemblyResult
            {
                Document = OmSceneBuilder.BuildShape(source, shape, shape.Name, options.IncludeCollision,
                    sourceIdentity: Path.GetFullPath(path), cancellationToken),
                MeshCount = 1
            };
        }
        else result = scenario is null ? LevelAssembler.Build(path, options, cancellationToken) :
            LevelAssembler.Build(scenario, options, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }
}
