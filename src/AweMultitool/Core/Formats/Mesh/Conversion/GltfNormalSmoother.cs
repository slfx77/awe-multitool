using System.Numerics;
using System.Runtime.InteropServices;
using SharpGLTF.Schema2;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>
///     Averages normals across vertices that share a position.
/// </summary>
/// <remarks>
///     Retro exporters split vertices per face because each corner carries its own UV and colour, so
///     SharpGLTF cannot weld them and every surface renders faceted. Averaging after the fact restores
///     smooth shading without disturbing the UV or colour splits.
/// </remarks>
internal static class GltfNormalSmoother
{
    /// <summary>Positions are quantised to this many units per axis before grouping.</summary>
    private const float PositionQuantum = 1024f;

    public static void SmoothNormals(ModelRoot model)
    {
        foreach (var mesh in model.LogicalMeshes)
        {
            foreach (var primitive in mesh.Primitives)
            {
                SmoothPrimitive(primitive);
            }
        }
    }

    private static void SmoothPrimitive(MeshPrimitive primitive)
    {
        var positionAccessor = primitive.GetVertexAccessor("POSITION");
        var normalAccessor = primitive.GetVertexAccessor("NORMAL");
        if (positionAccessor is null || normalAccessor is null)
        {
            return;
        }

        var positions = positionAccessor.AsVector3Array();
        var normals = normalAccessor.AsVector3Array();
        if (positions.Count == 0)
        {
            return;
        }

        var groups = new Dictionary<(int X, int Y, int Z), List<int>>();
        for (var i = 0; i < positions.Count; i++)
        {
            var p = positions[i];
            var key = (
                (int)MathF.Round(p.X * PositionQuantum),
                (int)MathF.Round(p.Y * PositionQuantum),
                (int)MathF.Round(p.Z * PositionQuantum));

            ref var list = ref CollectionsMarshal.GetValueRefOrAddDefault(groups, key, out var exists);
            if (!exists)
            {
                list = [];
            }

            list!.Add(i);
        }

        var modified = false;
        foreach (var group in groups.Values)
        {
            if (group.Count <= 1)
            {
                continue;
            }

            var sum = Vector3.Zero;
            foreach (var index in group)
            {
                sum += normals[index];
            }

            // Normals that cancel out belong to back-to-back faces, where averaging to nothing would
            // be worse than leaving them as they are.
            var length = sum.Length();
            if (length <= 0.001f)
            {
                continue;
            }

            sum /= length;
            foreach (var index in group)
            {
                normals[index] = sum;
            }

            modified = true;
        }

        if (modified)
        {
            // Mandatory after mutating an accessor in place, or the GLB fails validation.
            normalAccessor.UpdateBounds();
        }
    }
}