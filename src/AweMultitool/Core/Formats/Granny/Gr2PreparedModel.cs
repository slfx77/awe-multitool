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
    /// <param name="materials">Completed interpreted surfaces and wrap decisions.</param>
    /// <param name="textures">Independent encoded image snapshots.</param>
    /// <param name="scenes">Owned scene root definitions.</param>
    /// <param name="skeletalAnimations">Owned exact and compatibility channels.</param>
    /// <param name="extrasJson">Existing source compatibility provenance.</param>
    /// <param name="diagnostics">Existing immutable source diagnostic rows.</param>
    /// <param name="requiresLegacyBindExport">Whether unresolved authored binds prevent native admission.</param>
    /// <param name="nativePreviewLimitations">Existing explicit native limitations.</param>
    internal Gr2PreparedModel(string name, string? sourceIdentity, string? animationSourceIdentity,
        IEnumerable<ModelNode> nodes, IEnumerable<ModelSkin> skins, IEnumerable<ModelMesh> meshes,
        IEnumerable<RenderMaterial> materials, IEnumerable<ModelTexture> textures, IEnumerable<ModelScene> scenes,
        IEnumerable<ModelSkeletalAnimation> skeletalAnimations, string? extrasJson,
        IEnumerable<SceneDiagnostic> diagnostics, bool requiresLegacyBindExport,
        IEnumerable<string> nativePreviewLimitations)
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
        ExtrasJson = extrasJson;
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
        RequiresLegacyBindExport = requiresLegacyBindExport;
        NativePreviewLimitations = Array.AsReadOnly(nativePreviewLimitations.ToArray());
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
    /// <summary>Gets completed interpreted materials.</summary>
    internal IReadOnlyList<RenderMaterial> Materials { get; }
    /// <summary>Gets owned encoded texture snapshots.</summary>
    internal IReadOnlyList<ModelTexture> Textures { get; }
    /// <summary>Gets ordered scene definitions and their global roots.</summary>
    internal IReadOnlyList<ModelScene> Scenes { get; }
    /// <summary>Gets exact and historical animation channels in original prepared order.</summary>
    internal IReadOnlyList<ModelSkeletalAnimation> SkeletalAnimations { get; }
    /// <summary>Gets existing compatibility provenance without replacing source matrices.</summary>
    internal string? ExtrasJson { get; }
    /// <summary>Gets immutable source diagnostic rows.</summary>
    internal IReadOnlyList<SceneDiagnostic> Diagnostics { get; }
    /// <summary>Gets whether only historical bind export is available.</summary>
    internal bool RequiresLegacyBindExport { get; }
    /// <summary>Gets the exact existing native-admission limitations.</summary>
    internal IReadOnlyList<string> NativePreviewLimitations { get; }

    /// <summary>Creates independent compatibility output from prepared owners without decoding or source reads.</summary>
    /// <param name="cancellationToken">Cancels between owned component copies and before publication.</param>
    /// <returns>The existing legacy document with unchanged grouping, order, metadata and compatibility sidecars.</returns>
    /// <exception cref="OperationCanceledException">Compatibility assembly is canceled.</exception>
    internal LegacyModelDocument ToLegacyDocument(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = new LegacyModelDocument
        {
            Name = Name, SourceKind = ModelSourceKind.Granny2, SourceIdentity = SourceIdentity,
            AnimationSourceIdentity = AnimationSourceIdentity, ExtrasJson = ExtrasJson,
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
