// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Shares prepared vertex copying and normal resolution across legacy and direct scene composition.</summary>
internal static class ModelAppearanceGeometry
{
    /// <summary>Copies original vertex order and resolves missing normal directions through Shared.</summary>
    /// <param name="primitive">Borrowed vertices and triangle indices; source buffers remain unchanged.</param>
    /// <param name="cancellationToken">Cancels copying and incident-triangle reconstruction.</param>
    /// <returns>Owned normalized vertices preserving existing unit normals and render-vertex seams.</returns>
    /// <exception cref="InvalidDataException">Invalid geometry cannot supply a finite direction for a missing normal.</exception>
    internal static SceneVertex[] Vertices(ModelPrimitive primitive, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var vertices = new SceneVertex[primitive.Vertices.Length];
        for (var index = 0; index < primitive.Vertices.Length; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var vertex = primitive.Vertices[index];
            vertices[index] = new SceneVertex(vertex.Position, vertex.Normal, vertex.Color, vertex.TexCoord);
        }
        SceneVertexNormals.NormalizeAndRepair(vertices, primitive.Indices, cancellationToken);
        return vertices;
    }
}
