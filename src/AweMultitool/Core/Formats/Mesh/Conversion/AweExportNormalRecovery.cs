using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Retains unlit geometry with unusable authored normals through explicitly disclosed export placeholders.</summary>
internal static class AweExportNormalRecovery
{
    private const string MetadataName = "aweNormalRecovery";

    /// <summary>Replaces nonfinite normals only where an explicit unlit material makes their direction irrelevant.</summary>
    /// <param name="source">Geometry-prepared export input whose objects and buffers remain unchanged.</param>
    /// <param name="token">Cancellation during vertex scans, metadata preparation and collection copying.</param>
    /// <returns>The original input when no replacement applies; otherwise a snapshot borrowing unchanged content.</returns>
    /// <exception cref="InvalidDataException">Affected primitive metadata collides or geometry provenance is incomplete.</exception>
    /// <remarks>UnitZ is a storage placeholder, not a recovered direction. Its shading effect is zero only under
    /// the retained unlit material; no direction or error bound is claimed for relighting. Finite normals,
    /// positions, triangles (including degenerates), morphs and complete skin bindings are preserved. Native
    /// admission does not invoke this policy. Work and storage are linear in inspected vertices and existing
    /// collection/provenance sizes; only affected vertex buffers and metadata are copied.</remarks>
    internal static LegacyModelDocument Prepare(LegacyModelDocument source, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        token.ThrowIfCancellationRequested();
        LegacyModelDocument? result = null;
        Dictionary<(int Mesh, int Primitive), (int Mesh, int Primitive, JsonArray Vertices)>? geometryMappings = null;
        for (var meshIndex = 0; meshIndex < source.Meshes.Count; meshIndex++)
        {
            token.ThrowIfCancellationRequested();
            var mesh = source.Meshes[meshIndex];
            ModelMesh? replacement = null;
            for (var primitiveIndex = 0; primitiveIndex < mesh.Primitives.Count; primitiveIndex++)
            {
                token.ThrowIfCancellationRequested();
                var primitive = mesh.Primitives[primitiveIndex];
                if ((uint)primitive.MaterialIndex >= (uint)source.Materials.Count ||
                    !source.Materials[primitive.MaterialIndex].Unlit || !HasNonfiniteNormal(primitive, token)) continue;
                if (result is null)
                {
                    result = Snapshot(source, token);
                    geometryMappings = SourceMappings(source.ExtrasJson, token);
                }
                if (replacement is null)
                {
                    replacement = new ModelMesh { Name = mesh.Name, FrameTimes = mesh.FrameTimes };
                    CopyCollection(mesh.Primitives, replacement.Primitives, token);
                    result.Meshes[meshIndex] = replacement;
                }
                (int Mesh, int Primitive, JsonArray? Vertices) mapping = (meshIndex, primitiveIndex, null);
                if (geometryMappings is not null)
                {
                    if (!geometryMappings.TryGetValue((meshIndex, primitiveIndex), out var original))
                        throw new InvalidDataException("Geometry recovery metadata omits an exported primitive's source identities.");
                    mapping = original;
                }
                replacement.Primitives[primitiveIndex] = PreparePrimitive(primitive, mapping, token);
            }
        }
        if (result is not null)
            result.Diagnostics.Add(new SceneDiagnostic("awe.export.unlit-normal-placeholders", DocumentText.Raw(
                "Nonfinite unlit vertex normals use finite storage placeholders. Geometry and unlit shading are unchanged; " +
                "no source direction is recovered for relighting. Original Float32 bits and vertex identities are retained in primitive metadata.")));
        token.ThrowIfCancellationRequested();
        return result ?? source;
    }

    /// <summary>Finds a nonfinite component without treating finite zero normals as missing export data.</summary>
    /// <param name="source">The unchanged primitive.</param><param name="token">Cancels bounded vertex scans.</param>
    /// <returns>Whether at least one authored normal contains NaN or infinity.</returns>
    private static bool HasNonfiniteNormal(ModelPrimitive source, CancellationToken token)
    {
        for (var index = 0; index < source.Vertices.Length; index++)
        {
            if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
            if (!IsFinite(source.Vertices[index].Normal)) return true;
        }
        return false;
    }

    /// <summary>Copies only affected vertices and records their exact pre-replacement components and identities.</summary>
    /// <param name="source">The explicitly unlit primitive with at least one nonfinite normal.</param>
    /// <param name="mapping">Original mesh, primitive and optional compacted vertex identities.</param>
    /// <param name="token">Cancels copying and metadata serialization before publication.</param>
    /// <returns>A primitive sharing every attribute except its owned vertices and combined metadata.</returns>
    /// <exception cref="InvalidDataException">Metadata collides, is not an object, or cannot map every retained vertex.</exception>
    private static ModelPrimitive PreparePrimitive(ModelPrimitive source,
        (int Mesh, int Primitive, JsonArray? Vertices) mapping, CancellationToken token)
    {
        var extras = source.ExtrasJson is { } json
            ? JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Primitive metadata must be an object.")
            : new JsonObject();
        if (extras.ContainsKey(MetadataName))
            throw new InvalidDataException("Source primitive metadata already declares AWE normal recovery.");
        if (mapping.Vertices is { } sourceVertices && sourceVertices.Count != source.Vertices.Length)
            throw new InvalidDataException("Normal recovery requires a source identity for each retained vertex.");
        var vertices = new ModelVertex[source.Vertices.Length];
        var rows = new JsonArray();
        for (var index = 0; index < vertices.Length; index++)
        {
            if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
            var vertex = source.Vertices[index];
            if (IsFinite(vertex.Normal))
            {
                vertices[index] = vertex;
                continue;
            }
            vertices[index] = vertex with { Normal = Vector3.UnitZ };
            rows.Add(new JsonObject
            {
                ["sourceVertex"] = mapping.Vertices is null ? index : mapping.Vertices[index]!.GetValue<int>(),
                ["exportVertex"] = index,
                ["originalFloat32Bits"] = new JsonArray(Bits(vertex.Normal.X), Bits(vertex.Normal.Y), Bits(vertex.Normal.Z))
            });
        }
        extras.Add(MetadataName, new JsonObject
        {
            ["version"] = 1,
            ["policy"] = "unlit-nonfinite-normal-placeholder",
            ["sourceMesh"] = mapping.Mesh,
            ["sourcePrimitive"] = mapping.Primitive,
            ["placeholder"] = new JsonArray(0, 0, 1),
            ["unlitShadingErrorBound"] = 0,
            ["sourceDirectionRecovered"] = false,
            ["relightingAngularErrorBoundRadians"] = null,
            ["vertices"] = rows
        });
        token.ThrowIfCancellationRequested();
        var encoded = SceneJson.Serialize(extras);
        token.ThrowIfCancellationRequested();
        return new ModelPrimitive
        {
            Name = source.Name,
            MaterialIndex = source.MaterialIndex,
            Vertices = vertices,
            Indices = source.Indices,
            VertexSkin = source.VertexSkin,
            MorphTargets = source.MorphTargets,
            ExtrasJson = encoded
        };
    }

    /// <summary>Indexes original identities through the existing geometry-compaction receipt when present.</summary>
    /// <param name="json">Optional document metadata emitted by geometry preparation.</param>
    /// <param name="token">Cancels metadata traversal.</param>
    /// <returns>Original identities by prepared primitive, or null when geometry has not been compacted.</returns>
    /// <exception cref="InvalidDataException">Geometry provenance declares an exported primitive more than once.</exception>
    private static Dictionary<(int Mesh, int Primitive), (int Mesh, int Primitive, JsonArray Vertices)>?
        SourceMappings(string? json, CancellationToken token)
    {
        var meshes = json is null ? null : JsonNode.Parse(json)?["aweGeometryRecovery"]?["meshes"]?.AsArray();
        if (meshes is null) return null;
        var result = new Dictionary<(int, int), (int, int, JsonArray)>();
        foreach (var row in meshes)
        {
            token.ThrowIfCancellationRequested();
            if (row?["exportMesh"] is not { } mesh) continue;
            foreach (var item in row["primitives"]!.AsArray())
            {
                token.ThrowIfCancellationRequested();
                if (item?["exportPrimitive"] is not { } primitive) continue;
                if (!result.TryAdd((mesh.GetValue<int>(), primitive.GetValue<int>()),
                    (row["sourceMesh"]!.GetValue<int>(), item["sourcePrimitive"]!.GetValue<int>(),
                        item["sourceVertices"]!.AsArray())))
                    throw new InvalidDataException("Geometry recovery metadata repeats an exported primitive identity.");
            }
        }
        return result;
    }

    /// <summary>Copies document collections while borrowing unchanged immutable-by-convention source content.</summary>
    /// <param name="source">The retained source document.</param><param name="token">Cancels collection copying.</param>
    /// <returns>An owned document shell preserving source metadata, diagnostics, animation and scene order.</returns>
    private static LegacyModelDocument Snapshot(LegacyModelDocument source, CancellationToken token)
    {
        var result = new LegacyModelDocument
        {
            Name = source.Name,
            SourceKind = source.SourceKind,
            SourceIdentity = source.SourceIdentity,
            AnimationSourceIdentity = source.AnimationSourceIdentity,
            ExtrasJson = source.ExtrasJson,
            Animation = source.Animation,
            TriangleCount = source.TriangleCount,
            RequiresLegacyBindExport = source.RequiresLegacyBindExport
        };
        CopyCollection(source.Scenes, result.Scenes, token);
        CopyCollection(source.Nodes, result.Nodes, token);
        CopyCollection(source.Meshes, result.Meshes, token);
        CopyCollection(source.Materials, result.Materials, token);
        CopyCollection(source.Textures, result.Textures, token);
        CopyCollection(source.Skins, result.Skins, token);
        CopyCollection(source.SkeletalAnimations, result.SkeletalAnimations, token);
        CopyCollection(source.Diagnostics, result.Diagnostics, token);
        CopyCollection(source.NativePreviewLimitations, result.NativePreviewLimitations, token);
        return result;
    }

    /// <summary>Copies ordered references with cancellation at bounded intervals.</summary>
    /// <typeparam name="T">The unchanged element type.</typeparam><param name="source">Borrowed elements.</param>
    /// <param name="destination">Owned destination collection.</param><param name="token">Cancels copying.</param>
    private static void CopyCollection<T>(IReadOnlyList<T> source, List<T> destination, CancellationToken token)
    {
        for (var index = 0; index < source.Count; index++)
        {
            if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
            destination.Add(source[index]);
        }
    }

    /// <summary>Checks every component without normalizing or changing authored finite values.</summary>
    /// <param name="value">The original normal.</param><returns>Whether all components are finite.</returns>
    private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    /// <summary>Preserves a Float32 component including its NaN payload, sign and signed zero.</summary>
    /// <param name="value">The unchanged source component.</param><returns>Eight invariant hexadecimal digits.</returns>
    private static string Bits(float value) => BitConverter.SingleToUInt32Bits(value).ToString("X8", CultureInfo.InvariantCulture);
}
