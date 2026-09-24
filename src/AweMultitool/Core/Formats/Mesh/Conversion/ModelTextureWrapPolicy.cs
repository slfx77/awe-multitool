// SPDX-License-Identifier: 0BSD
using System.Numerics;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Shares the existing geometry-derived texture-wrap decision between legacy and Shared presentation documents.</summary>
internal static class ModelTextureWrapPolicy
{
    /// <summary>Applies geometry-derived wrapping to prepared per-material samplers without changing image bindings or mip filters.</summary>
    /// <param name="materials">Ordinary materials with independently registered sampler indices.</param>
    /// <param name="samplers">The preparation's mutable sampler storage, not yet published in a document.</param>
    /// <param name="meshes">Final prepared geometry whose entire UV domain participates.</param>
    /// <param name="cancellationToken">Cancels coordinate traversal and sampler replacement.</param>
    internal static void Apply(IReadOnlyList<SceneMaterial> materials, IList<SceneSampler> samplers,
        IEnumerable<SceneMesh> meshes, CancellationToken cancellationToken)
    {
        var repeats = Evaluate(materials.Count,
            meshes.SelectMany(static mesh => mesh.Primitives).Select(static primitive =>
                (primitive.MaterialIndex ?? -1, primitive.Vertices.Select(static vertex => vertex.TexCoord))), cancellationToken);
        for (var index = 0; index < materials.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (materials[index].Texture is not { } binding) continue;
            var wrap = repeats[index] ? SceneTextureWrap.Repeat : SceneTextureWrap.ClampToEdge;
            samplers[binding.SamplerIndex] = samplers[binding.SamplerIndex] with { WrapU = wrap, WrapV = wrap };
        }
    }

    /// <summary>Marks materials that use any UV outside the sheet plus the original one-over-512 tolerance.</summary>
    /// <param name="materialCount">The material-domain size; invalid primitive indices retain their existing ignored behavior.</param>
    /// <param name="primitives">Borrowed material indices and the complete final vertex UV sequences.</param>
    /// <param name="cancellationToken">Cancels primitive traversal and checks at bounded intervals through vertex coordinates.</param>
    /// <returns>One repeat decision per material; unused or entirely in-range materials clamp.</returns>
    /// <remarks>Both axes share the material decision. NaN comparisons retain existing behavior; callers validate geometry separately.</remarks>
    internal static bool[] Evaluate(int materialCount,
        IEnumerable<(int MaterialIndex, IEnumerable<Vector2> Coordinates)> primitives,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(materialCount);
        ArgumentNullException.ThrowIfNull(primitives);
        cancellationToken.ThrowIfCancellationRequested();
        const float tolerance = 1f / 512f;
        var repeats = new bool[materialCount];
        foreach (var (materialIndex, coordinates) in primitives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((uint)materialIndex >= (uint)repeats.Length || repeats[materialIndex]) continue;
            var count = 0;
            foreach (var uv in coordinates)
            {
                if ((count++ & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                if (uv.X < -tolerance || uv.X > 1f + tolerance || uv.Y < -tolerance || uv.Y > 1f + tolerance)
                {
                    repeats[materialIndex] = true;
                    break;
                }
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return repeats;
    }
}
