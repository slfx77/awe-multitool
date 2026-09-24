using System.Numerics;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Retains the capture viewer's sky exclusion while including sprites and every flipbook frame.</summary>
internal sealed class CaptureSceneBounds
{
    private readonly ScenePresentationWorkspace _presentation;
    private readonly Bounds3[][] _rigidBounds;

    /// <summary>Caches capture geometry boxes and inherited sky flags without changing interactive viewer framing.</summary>
    /// <param name="document">The admitted capture document.</param>
    /// <param name="sceneIndex">The selected scene whose pose will be measured.</param>
    /// <param name="cancellationToken">Cancellation checked during hierarchy traversal.</param>
    internal CaptureSceneBounds(ModelDocument document, int sceneIndex, CancellationToken cancellationToken)
    {
        _presentation = new ScenePresentationWorkspace(document, sceneIndex, cancellationToken);
        _rigidBounds = new Bounds3[document.Meshes.Count][];
        // ASE uses the lossless shared GLB writer. The retained OMT/Granny writer builds
        // triangles, drops unused vertices and combines primitives with the same material.
        var preservePrimitives = document.SourceFormat == "ASE";
        for (var meshIndex = 0; meshIndex < document.Meshes.Count; meshIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var primitives = document.Meshes[meshIndex].Primitives;
            var bounds = new Bounds3[primitives.Count];
            var materialBounds = new Dictionary<int, (Bounds3 Bounds, Vector3 Displacement)>();
            for (var primitiveIndex = 0; primitiveIndex < primitives.Count; primitiveIndex++)
            {
                var primitive = primitives[primitiveIndex];
                var (baseBounds, displacement) = GeometryBounds(primitive, preservePrimitives, cancellationToken);
                bounds[primitiveIndex] = Expand(baseBounds, displacement);
                if (preservePrimitives) continue;
                var material = primitive.MaterialIndex ?? -1;
                materialBounds[material] = materialBounds.TryGetValue(material, out var previous)
                    ? (Union(previous.Bounds, baseBounds), Vector3.Max(previous.Displacement, displacement))
                    : (baseBounds, displacement);
            }
            if (!preservePrimitives)
                for (var primitiveIndex = 0; primitiveIndex < primitives.Count; primitiveIndex++)
                {
                    if ((primitiveIndex & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
                    var combined = materialBounds[primitives[primitiveIndex].MaterialIndex ?? -1];
                    bounds[primitiveIndex] = Expand(combined.Bounds, combined.Displacement);
                }
            _rigidBounds[meshIndex] = bounds;
        }
    }

    /// <summary>Reproduces the retained capture viewer's local geometry boxes and posed skin bounds.</summary>
    /// <param name="pose">The capture's borrowed rest or animated pose.</param>
    /// <param name="cancellationToken">Cancellation checked between instances and within skinned index streams.</param>
    /// <returns>World bounds outside sky subtrees, or null when no geometry remains.</returns>
    /// <exception cref="ArgumentException">The pose belongs to another document or selected scene.</exception>
    /// <exception cref="InvalidOperationException">The pose has not been sampled completely.</exception>
    /// <remarks>Rigid bounds retain the GLTFLoader morph envelope rather than following the current morph
    /// weights. Hidden flipbook frames and sprites remain included. Skinned GLBs emitted by the retained
    /// writer have identity mesh nodes, so their posed world bounds already are the viewer's mesh-local
    /// bounds. This policy is specific to capture compatibility; interactive framing remains unchanged.</remarks>
    internal Bounds3? Measure(ScenePoseWorkspace pose, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pose);
        cancellationToken.ThrowIfCancellationRequested();
        if (!ReferenceEquals(pose.Document, _presentation.Document) || pose.SceneIndex != _presentation.SceneIndex)
            throw new ArgumentException("Capture bounds require the admitted document and selected scene's pose.", nameof(pose));
        if (!pose.HasPose) throw new InvalidOperationException("Capture bounds require a complete scene pose.");
        Bounds3? result = null;
        for (var instanceIndex = 0; instanceIndex < pose.Instances.Count; instanceIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var instance = pose.Instances[instanceIndex];
            if (_presentation.IsSky(instance.NodeIndex)) continue;
            var bounds = instance.SkinIndex.HasValue
                ? SkinBounds(pose, instanceIndex, cancellationToken)
                : Transform(_rigidBounds[instance.MeshIndex][instance.PrimitiveIndex],
                    pose.WorldMatrices.Span[instance.NodeIndex]);
            result = result is null ? bounds : Union(result, bounds);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Measures a GLB vertex domain and the bundled GLTFLoader's symmetric morph envelope.</summary>
    /// <param name="primitive">The normalized geometry whose source ordering is unchanged.</param>
    /// <param name="includeUnused">Whether the source's GLB writer retains vertices outside triangle indices.</param>
    /// <param name="cancellationToken">Cancellation checked throughout vertex and target traversal.</param>
    /// <returns>Local base bounds and the largest absolute displacement in each axis.</returns>
    /// <remarks>The loader uses the maximum across targets, not their sum. ASE animation interpolates
    /// whole-mesh poses, so this also retains the loader's intentional keyframe-animation envelope.</remarks>
    private static (Bounds3 Bounds, Vector3 Displacement) GeometryBounds(ScenePrimitive primitive, bool includeUnused,
        CancellationToken cancellationToken)
    {
        var minimum = new Vector3(float.PositiveInfinity);
        var maximum = new Vector3(float.NegativeInfinity);
        var displacement = Vector3.Zero;
        var count = includeUnused ? primitive.Vertices.Count : primitive.Indices.Count;
        for (var item = 0; item < count; item++)
        {
            if ((item & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
            var vertex = includeUnused ? item : primitive.Indices[item];
            var position = primitive.Vertices[vertex].Position;
            minimum = Vector3.Min(minimum, position);
            maximum = Vector3.Max(maximum, position);
            for (var target = 0; target < primitive.MorphTargets.Count; target++)
            {
                if ((target & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                displacement = Vector3.Max(displacement, Vector3.Abs(primitive.MorphTargets[target].PositionDeltas[vertex]));
            }
        }
        return (new Bounds3(minimum, maximum), displacement);
    }

    /// <summary>Measures indexed posed skin vertices without applying the source mesh transform a second time.</summary>
    /// <param name="pose">The complete borrowed pose.</param>
    /// <param name="instanceIndex">An exact draw identity in the pose.</param>
    /// <param name="cancellationToken">Cancellation checked within the index stream.</param>
    /// <returns>The skin's finite world bounds.</returns>
    private static Bounds3 SkinBounds(ScenePoseWorkspace pose, int instanceIndex, CancellationToken cancellationToken)
    {
        var identity = pose.Instances[instanceIndex];
        var primitive = pose.Document.Meshes[identity.MeshIndex].Primitives[identity.PrimitiveIndex];
        var positions = pose.GetWorldPositions(instanceIndex).Span;
        var minimum = new Vector3(float.PositiveInfinity);
        var maximum = new Vector3(float.NegativeInfinity);
        for (var index = 0; index < primitive.Indices.Count; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            var position = positions[primitive.Indices[index]];
            minimum = Vector3.Min(minimum, position);
            maximum = Vector3.Max(maximum, position);
        }
        return new Bounds3(minimum, maximum);
    }

    /// <summary>Transforms all eight box corners, preserving the viewer's box-before-transform framing.</summary>
    /// <param name="bounds">The cached local bounds.</param>
    /// <param name="world">The sampled node's complete world transform.</param>
    /// <returns>The transformed axis-aligned box, including corners without a corresponding source vertex.</returns>
    private static Bounds3 Transform(Bounds3 bounds, Matrix4x4 world)
    {
        var minimum = new Vector3(float.PositiveInfinity);
        var maximum = new Vector3(float.NegativeInfinity);
        for (var corner = 0; corner < 8; corner++)
        {
            var point = new Vector3((corner & 1) == 0 ? bounds.Minimum.X : bounds.Maximum.X,
                (corner & 2) == 0 ? bounds.Minimum.Y : bounds.Maximum.Y,
                (corner & 4) == 0 ? bounds.Minimum.Z : bounds.Maximum.Z);
            point = Vector3.Transform(point, world);
            minimum = Vector3.Min(minimum, point);
            maximum = Vector3.Max(maximum, point);
        }
        return new Bounds3(minimum, maximum);
    }

    /// <summary>Combines two finite boxes without retaining sampled geometry.</summary>
    /// <param name="left">The existing aggregate.</param>
    /// <param name="right">The next geometry box.</param>
    /// <returns>The smallest axis-aligned box containing both inputs.</returns>
    private static Bounds3 Union(Bounds3 left, Bounds3 right) =>
        new(Vector3.Min(left.Minimum, right.Minimum), Vector3.Max(left.Maximum, right.Maximum));

    /// <summary>Applies the loader's symmetric displacement envelope after primitive grouping.</summary>
    /// <param name="bounds">The geometry's base box.</param>
    /// <param name="displacement">The maximum absolute target displacement in each axis.</param>
    /// <returns>The expanded local box.</returns>
    private static Bounds3 Expand(Bounds3 bounds, Vector3 displacement) =>
        new(bounds.Minimum - displacement, bounds.Maximum + displacement);
}
