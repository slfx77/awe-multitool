// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owns a completed Granny 2 appearance with global indices, independent of type trees and decoder callbacks.</summary>
/// <remarks>Collections are frozen after the single preparation pass. Internal node and buffer values are borrowed
/// read-only by native composition; lazy compatibility output receives independent mutable copies.</remarks>
internal sealed class Gr2PreparedModel
{
    /// <summary>Freezes completed, exclusively owned preparation without retaining transient source caches.</summary>
    /// <param name="name">The model and scene label.</param>
    /// <param name="sourceIdentity">Explicit model source identity.</param>
    /// <param name="animationSourceIdentity">Explicit selected animation identity.</param>
    /// <param name="nodes">Globally indexed owned nodes.</param>
    /// <param name="skins">Owned complete palettes and exact and historical inverse binds.</param>
    /// <param name="meshes">Owned material-group geometry.</param>
    /// <param name="materials">Legacy appearance summaries and wrap decisions; unresolved authored textures remain separate requirements.</param>
    /// <param name="textures">Independent encoded image snapshots.</param>
    /// <param name="scenes">Owned scene root definitions.</param>
    /// <param name="skeletalAnimations">Owned exact and compatibility channels.</param>
    /// <param name="extrasJson">Existing source compatibility provenance.</param>
    /// <param name="diagnostics">Existing immutable source diagnostic rows.</param>
    /// <param name="requiresLegacyBindExport">Whether unresolved authored binds prevent native admission.</param>
    /// <param name="nativePreviewLimitations">Existing explicit native limitations.</param>
    /// <param name="sourceImages">Inspection-only original image constituents; null preserves conversion.</param>
    /// <param name="sourceMaterials">Inspection-only surfaces in the same indices as materials.</param>
    /// <param name="nativeStates">Owned original-address and constituent mappings.</param>
    /// <param name="unresolvedMaterials">Conversion-only material overrides keyed by exact prepared slot, retaining failed authored texture preparation.</param>
    /// <param name="retainedRigs">Original Granny 2 frames and controls, independent of the compatibility split rig.</param>
    /// <exception cref="ArgumentException">Inspection collections are incomplete, or unresolved overrides have invalid slots, labels or requirements.</exception>
    internal Gr2PreparedModel(string name, string? sourceIdentity, string? animationSourceIdentity,
        IEnumerable<ModelNode> nodes, IEnumerable<ModelSkin> skins, IEnumerable<ModelMesh> meshes,
        IEnumerable<RenderMaterial> materials, IEnumerable<ModelTexture> textures, IEnumerable<ModelScene> scenes,
        IEnumerable<ModelSkeletalAnimation> skeletalAnimations, string? extrasJson,
        IEnumerable<SceneDiagnostic> diagnostics, bool requiresLegacyBindExport,
        IEnumerable<string> nativePreviewLimitations, IEnumerable<SceneImage>? sourceImages = null,
        IEnumerable<SceneMaterial>? sourceMaterials = null, IEnumerable<SceneNativeState>? nativeStates = null,
        IReadOnlyDictionary<int, SceneMaterial>? unresolvedMaterials = null,
        IEnumerable<Gr2RetainedRig>? retainedRigs = null)
    {
        Name = name;
        SourceIdentity = sourceIdentity;
        AnimationSourceIdentity = animationSourceIdentity;
        Nodes = Array.AsReadOnly(nodes.ToArray());
        Skins = Array.AsReadOnly(skins.ToArray());
        Meshes = Array.AsReadOnly(meshes.ToArray());
        Materials = Array.AsReadOnly(materials.ToArray());
        Textures = Array.AsReadOnly(textures.ToArray());
        Scenes = Array.AsReadOnly(scenes.ToArray());
        SkeletalAnimations = Array.AsReadOnly(skeletalAnimations.ToArray());
        RetainedRigs = Array.AsReadOnly(retainedRigs?.ToArray() ?? []);
        ExtrasJson = extrasJson;
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
        RequiresLegacyBindExport = requiresLegacyBindExport;
        NativePreviewLimitations = Array.AsReadOnly(nativePreviewLimitations.ToArray());
        if ((sourceImages is null) != (sourceMaterials is null))
            throw new ArgumentException("Inspection images and materials must be supplied together.");
        SourceImages = sourceImages is null ? null : Array.AsReadOnly(sourceImages.ToArray());
        SourceMaterials = sourceMaterials is null ? null : Array.AsReadOnly(sourceMaterials.ToArray());
        if (SourceMaterials is not null && SourceMaterials.Count != Materials.Count)
            throw new ArgumentException("Inspection materials must preserve prepared material indices.", nameof(sourceMaterials));
        NativeStates = Array.AsReadOnly(nativeStates?.ToArray() ?? []);
        if (unresolvedMaterials is not null && (unresolvedMaterials.Count > Materials.Count ||
            IsInspection && unresolvedMaterials.Count != 0))
            throw new ArgumentException("Unresolved conversion materials must fit their prepared material domain.", nameof(unresolvedMaterials));
        var overrides = new Dictionary<int, SceneMaterial>(unresolvedMaterials?.Count ?? 0);
        if (unresolvedMaterials is not null)
        {
            foreach (var (index, material) in unresolvedMaterials)
            {
                if ((uint)index >= (uint)Materials.Count || material?.Source?.RequiredPreparation is null ||
                    !StringComparer.Ordinal.Equals(material.Name, Materials[index].Name))
                    throw new ArgumentException("Unresolved conversion material identity or preparation requirement is invalid.", nameof(unresolvedMaterials));
                overrides.Add(index, material);
            }
        }
        UnresolvedMaterials = new System.Collections.ObjectModel.ReadOnlyDictionary<int, SceneMaterial>(overrides);
    }

    /// <summary>Gets the existing document label.</summary>
    internal string Name { get; }
    /// <summary>Gets the explicit model identity.</summary>
    internal string? SourceIdentity { get; }
    /// <summary>Gets the explicit selected animation identity.</summary>
    internal string? AnimationSourceIdentity { get; }
    /// <summary>Gets global node order and unchanged exact and compatibility placements.</summary>
    internal IReadOnlyList<ModelNode> Nodes { get; }
    /// <summary>Gets global skin palettes and inverse binds.</summary>
    internal IReadOnlyList<ModelSkin> Skins { get; }
    /// <summary>Gets prepared material-group geometry.</summary>
    internal IReadOnlyList<ModelMesh> Meshes { get; }
    /// <summary>Gets legacy appearance summaries; unresolved authored texture requirements remain separate from these defaults.</summary>
    internal IReadOnlyList<RenderMaterial> Materials { get; }
    /// <summary>Gets owned encoded texture snapshots.</summary>
    internal IReadOnlyList<ModelTexture> Textures { get; }
    /// <summary>Gets ordered scene definitions and their global roots.</summary>
    internal IReadOnlyList<ModelScene> Scenes { get; }
    /// <summary>Gets exact and historical animation channels in original prepared order.</summary>
    internal IReadOnlyList<ModelSkeletalAnimation> SkeletalAnimations { get; }
    /// <summary>Original owned rigs and exact bindings, retained without changing legacy document output.</summary>
    internal IReadOnlyList<Gr2RetainedRig> RetainedRigs { get; }
    /// <summary>Gets existing compatibility provenance without replacing source matrices.</summary>
    internal string? ExtrasJson { get; }
    /// <summary>Gets immutable source diagnostic rows.</summary>
    internal IReadOnlyList<SceneDiagnostic> Diagnostics { get; }
    /// <summary>Gets whether only historical bind export is available.</summary>
    internal bool RequiresLegacyBindExport { get; }
    /// <summary>Gets the exact existing native-admission limitations.</summary>
    internal IReadOnlyList<string> NativePreviewLimitations { get; }
    /// <summary>Gets whether this preparation retains unresolved source inputs instead of decoded appearance.</summary>
    internal bool IsInspection => SourceImages is not null;
    /// <summary>Gets owned original encoded image constituents, or null for conversion preparation.</summary>
    internal IReadOnlyList<SceneImage>? SourceImages { get; }
    /// <summary>Gets inspection surfaces indexed exactly like Materials, or null for conversion preparation.</summary>
    internal IReadOnlyList<SceneMaterial>? SourceMaterials { get; }
    /// <summary>Gets immutable conversion-only overrides for authored texture slots whose actual preparation did not produce pixels.</summary>
    /// <remarks>Keys retain prepared material indices. These requirements do not change inspection purpose or legacy browser appearance.</remarks>
    internal IReadOnlyDictionary<int, SceneMaterial> UnresolvedMaterials { get; }
    /// <summary>Gets original-address mappings and constituent groups independent of the source tree.</summary>
    internal IReadOnlyList<SceneNativeState> NativeStates { get; }

    /// <summary>Creates independent compatibility output from prepared owners without decoding or source reads.</summary>
    /// <param name="cancellationToken">Cancels between owned component copies and before publication.</param>
    /// <returns>The existing legacy document with unchanged grouping, order, metadata and compatibility sidecars.</returns>
    /// <exception cref="OperationCanceledException">Compatibility assembly is canceled.</exception>
    /// <exception cref="NotSupportedException">Inspection-only material inputs require actual appearance preparation.</exception>
    internal LegacyModelDocument ToLegacyDocument(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (IsInspection)
            throw new NotSupportedException("Granny 2 inspection requires material preparation before legacy assembly.");
        var document = new LegacyModelDocument
        {
            Name = Name,
            SourceKind = ModelSourceKind.Granny2,
            SourceIdentity = SourceIdentity,
            AnimationSourceIdentity = AnimationSourceIdentity,
            ExtrasJson = ExtrasJson,
            RequiresLegacyBindExport = RequiresLegacyBindExport
        };
        foreach (var node in Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            document.Nodes.Add(GrannyPreparationCopy.Node(node));
        }
        foreach (var skin in Skins)
        {
            cancellationToken.ThrowIfCancellationRequested();
            document.Skins.Add(GrannyPreparationCopy.Skin(skin));
        }
        foreach (var mesh in Meshes)
            document.Meshes.Add(GrannyPreparationCopy.Mesh(mesh, cancellationToken));
        foreach (var material in Materials)
        {
            cancellationToken.ThrowIfCancellationRequested();
            document.Materials.Add(GrannyPreparationCopy.Material(material));
        }
        foreach (var texture in Textures)
        {
            cancellationToken.ThrowIfCancellationRequested();
            document.Textures.Add(GrannyPreparationCopy.Texture(texture));
        }
        foreach (var scene in Scenes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            document.Scenes.Add(GrannyPreparationCopy.Scene(scene));
        }
        foreach (var animation in SkeletalAnimations)
            document.SkeletalAnimations.Add(GrannyPreparationCopy.Animation(animation, cancellationToken));
        document.Diagnostics.AddRange(Diagnostics);
        document.NativePreviewLimitations.AddRange(NativePreviewLimitations);
        document.RecomputeTriangleCount();
        cancellationToken.ThrowIfCancellationRequested();
        return document;
    }
}
