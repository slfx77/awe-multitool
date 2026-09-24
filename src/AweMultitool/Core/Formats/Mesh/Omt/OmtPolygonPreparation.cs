// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>Prepares OMT polygon corners using the existing presentation coordinate and normal rules.</summary>
/// <remarks>This compatibility preparation does not validate or reinterpret the source schema.
/// Unavailable positions become zero; unresolved nonfinite normals remain nonfinite.</remarks>
internal static class OmtPolygonPreparation
{
    /// <summary>Appends duplicated corners and a triangle fan in right-handed Y-up presentation coordinates.</summary>
    /// <param name="polygon">The borrowed polygon supplying corner indices, UVs, and its authored normal.</param>
    /// <param name="shape">The borrowed position and normal tables referenced by the corners.</param>
    /// <param name="vertices">The destination vertex list, whose current count determines fan indices.</param>
    /// <param name="indices">The destination triangle indices, appended in stored corner order.</param>
    /// <param name="normalFallbackVertices">Destination indices whose nonfinite corner normal used the authored polygon normal.</param>
    /// <param name="cancellationToken">Cancels corner and fan emission; partially appended destinations must then be discarded.</param>
    /// <exception cref="ArgumentNullException">A polygon, shape, or destination is null.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested before or during emission.</exception>
    internal static void Append(OmPolygon polygon, OmShape shape, List<SceneVertex> vertices,
        List<int> indices, List<int> normalFallbackVertices, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(indices);
        ArgumentNullException.ThrowIfNull(normalFallbackVertices);
        cancellationToken.ThrowIfCancellationRequested();
        if (polygon.Vertices.Length < 3)
        {
            return;
        }

        var baseIndex = vertices.Count;
        foreach (var corner in polygon.Vertices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var position = (uint)corner.VertexIndex < (uint)shape.Vertices.Length
                ? shape.Vertices[corner.VertexIndex]
                : Vector3.Zero;
            var normal = (uint)corner.NormalIndex < (uint)shape.Normals.Length
                ? shape.Normals[corner.NormalIndex]
                : polygon.Normal;

            // Reuse the authored direction rather than inventing its sign from polygon winding.
            if (!IsFinite(normal) && IsFinite(polygon.Normal) && polygon.Normal.LengthSquared() >= 1e-12f)
            {
                normal = polygon.Normal;
                normalFallbackVertices.Add(vertices.Count);
            }

            if (normal.LengthSquared() < 1e-12f)
            {
                normal = Vector3.UnitY;
            }

            // Stored V is negated and bottom-up, so top-down V is 1 + the stored value.
            vertices.Add(new SceneVertex(
                ToPresentation(position),
                Vector3.Normalize(ToPresentation(normal)),
                Vector4.One,
                new Vector2(corner.U, 1f + corner.V)));
        }

        // Negating Z turns stored clockwise-front faces into counter-clockwise-front faces.
        // A second reversal would make the existing single-sided presentation face inward.
        for (var i = 1; i + 1 < polygon.Vertices.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            indices.Add(baseIndex);
            indices.Add(baseIndex + i);
            indices.Add(baseIndex + i + 1);
        }
    }

    /// <summary>Records converted corners that substituted an authored polygon normal for a nonfinite corner normal.</summary>
    /// <param name="indices">Primitive vertex indices in emitted order; the list is borrowed only during serialization.</param>
    /// <returns>The existing object-shaped normal provenance, or null when no substitution occurred.</returns>
    /// <exception cref="ArgumentNullException">The index list is null.</exception>
    internal static string? Metadata(IReadOnlyList<int> indices)
    {
        ArgumentNullException.ThrowIfNull(indices);
        if (indices.Count == 0)
        {
            return null;
        }

        var vertices = new JsonArray();
        foreach (var index in indices)
        {
            vertices.Add(JsonValue.Create(index));
        }

        return new JsonObject
        {
            ["aweOmtNormalFallback"] = new JsonObject
            {
                ["version"] = 1,
                ["policy"] = "authored-polygon-normal-for-nonfinite-corner",
                ["vertexIndices"] = vertices
            }
        }.ToJsonString();
    }

    /// <summary>Checks whether an authored direction has three finite components before normalization.</summary>
    /// <param name="value">The original corner or polygon normal.</param>
    /// <returns>True when no component is NaN or infinite.</returns>
    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    /// <summary>Changes the engine's left-handed Y-up coordinates to right-handed Y-up coordinates.</summary>
    /// <param name="value">An engine-space position or direction, including any original nonfinite components.</param>
    /// <returns>The same X and Y components with the Z component negated.</returns>
    private static Vector3 ToPresentation(Vector3 value) => value with { Z = -value.Z };
}
