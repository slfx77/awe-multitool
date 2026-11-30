// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Prepares existing OMT model appearance directly in Shared, independently of original-source conversion.</summary>
internal static class OmtModelAppearanceBuilder
{
    internal const string Profile = "awt-omt-appearance-v1";
    private const long MaximumGeometryBytes = 512L * 1024 * 1024;

    /// <summary>Reads one exact retained shape and required companions without constructing a legacy model or serialized GLB.</summary>
    /// <param name="source">The caller-owned directory and source handle retained through preparation.</param>
    /// <param name="entry">The exact original shape occurrence, not a replacement with equal fields.</param>
    /// <param name="name">The presentation label, separate from occurrence identity.</param>
    /// <param name="includeCollision">Whether absent/negative material links are explicitly visible.</param>
    /// <param name="sourceIdentity">The caller's source identity, or null when not supplied.</param>
    /// <param name="cancellationToken">Cancellation linked to the retained source lifetime during all reads and conversion.</param>
    /// <returns>Owned ordinary Shared geometry, prepared PNGs and separate parsed-original metadata.</returns>
    /// <exception cref="ArgumentException">The entry is not a shape from the retained directory.</exception>
    internal static ModelDocument BuildShape(OmSceneSource source, ArchiveEntry entry, string name,
        bool includeCollision = false, string? sourceIdentity = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(entry);
        source.GetOrdinal(entry);
        if (entry.Directory != OmtFile.ShapeType) throw new ArgumentException("The selected OMT occurrence is not a shape.", nameof(entry));
        return Build(source, [entry], name, includeCollision, sourceIdentity, cancellationToken);
    }

    /// <summary>Prepares all original shape occurrences in directory order, retaining hidden shape identities as meshless nodes.</summary>
    internal static ModelDocument BuildScene(OmSceneSource source, string name, bool includeCollision = false,
        string? sourceIdentity = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Build(source, source.Entries.Where(static entry => entry.Directory == OmtFile.ShapeType), name,
            includeCollision, sourceIdentity, cancellationToken);
    }

    /// <summary>Shares one set of material, image and source-metadata owners across selected shapes.</summary>
    private static ModelDocument Build(OmSceneSource source, IEnumerable<ArchiveEntry> entries, string name,
        bool includeCollision, string? sourceIdentity, CancellationToken cancellationToken)
    {
        using var input = new OmSceneInput(source, cancellationToken);
        input.CheckCancellation();
        if (source.Entries.Count > ModelDocument.MaximumNativeStates)
            throw new NotSupportedException("OMT presentation exceeds its 65,536 directory-entry admission limit.");
        var metadata = new OmtAppearanceMetadata(sourceIdentity);
        var materials = new OmtAppearanceMaterials(source, metadata, input.CancellationToken);
        var nodes = new List<SceneNode>();
        var meshes = new List<SceneMesh>();
        long geometryBytes = 0;
        foreach (var entry in entries)
        {
            input.CheckCancellation();
            var ordinal = source.GetOrdinal(entry);
            var shape = input.ReadShape(entry);
            AdmitGeometry(shape, ref geometryBytes, input.CancellationToken);
            metadata.Capture(shape, entry, ordinal, nodes.Count, input.CancellationToken);
            var primitives = new List<ScenePrimitive>();
            foreach (var group in shape.Polygons.GroupBy(static polygon => polygon.MaterialChunkId))
            {
                input.CheckCancellation();
                if (!includeCollision && !materials.HasMaterial(group.Key)) continue;
                var material = materials.Resolve(input, group.Key);
                var vertices = new List<SceneVertex>();
                var indices = new List<int>();
                var fallback = new List<int>();
                foreach (var polygon in group)
                    OmtPolygonPreparation.Append(polygon, shape, vertices, indices, fallback, input.CancellationToken);
                if (indices.Count == 0) continue;
                primitives.Add(new ScenePrimitive($"{shape.Name}_mat{group.Key}", vertices, indices, material,
                    SceneColorEncoding.UnsignedByteNormalized, extrasJson: OmtPolygonPreparation.Metadata(fallback)));
            }
            int? meshIndex = null;
            if (primitives.Count > 0)
            {
                meshIndex = meshes.Count;
                meshes.Add(new SceneMesh(shape.Name, primitives));
            }
            nodes.Add(new SceneNode(shape.Name, Matrix4x4.Identity, meshIndex: meshIndex,
                extrasJson: new JsonObject
                {
                    ["aweOmtAppearance"] = new JsonObject
                    {
                        ["directoryOrdinal"] = ordinal,
                        ["chunkId"] = entry.Id,
                        ["includeCollision"] = includeCollision,
                        ["drawable"] = meshIndex.HasValue
                    }
                }.ToJsonString()));
        }
        var completedMeshes = materials.Complete(meshes, input.CancellationToken);
        var document = new ModelDocument("OMT", name, [new SceneDefinition(name, Enumerable.Range(0, nodes.Count))],
            nodes, completedMeshes, materials.Materials, materials.Images, materials.Samplers, sourceIdentity: sourceIdentity,
            extrasJson: new JsonObject { ["aweOmtAppearanceProfile"] = Profile }.ToJsonString(),
            units: SceneUnits.Unknown, sourceBasis: new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ,
                SceneHandedness.RightHanded, normalizedByReader: true, provenance: SceneValueProvenance.ReverseEngineered,
                evidence: "Prepared OMT presentation negates source Z, retains stored clockwise polygon fan order, and maps V to 1+V. Physical units remain unknown."),
            nativeStates: metadata.States, diagnostics: [new SceneDiagnostic("awt.omt.derived-appearance", DocumentText.Raw(
                "Prepared appearance retains the existing unlit material, fan triangulation and collision visibility rules. Parsed-original data is separate; original-source conversion retains its own source declarations."))]);
        SceneValidation.Validate(document, input.CancellationToken);
        return document;
    }

    /// <summary>Bounds expanded polygon storage and original parsed vectors before constructing immutable presentation arrays.</summary>
    private static void AdmitGeometry(OmShape shape, ref long total, CancellationToken token)
    {
        total = checked(total + 4096 + 48L * shape.Vertices.Length + 48L * shape.Normals.Length);
        foreach (var polygon in shape.Polygons)
        {
            token.ThrowIfCancellationRequested();
            total = checked(total + 512 + 256L * polygon.Vertices.Length);
            if (total > MaximumGeometryBytes) throw new NotSupportedException("OMT prepared geometry exceeds its 512 MiB working estimate.");
        }
        if (total > MaximumGeometryBytes) throw new NotSupportedException("OMT prepared geometry exceeds its 512 MiB working estimate.");
    }
}
