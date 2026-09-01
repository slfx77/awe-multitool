using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Helpers;

internal readonly record struct EdgeStretchMetrics(
    float Maximum, float WorstFrameP99, int Edges, int WorstFrameOverThree);

internal readonly record struct ScaleAwareEdgeChangeMetrics(
    float WorstFrameP99OverBindP99,
    float MaximumOverLongestBind,
    int Edges);

/// <summary>Evaluates skeletal animation directly from the renderer-neutral model IR.</summary>
internal static class SkinnedAnimationAssert
{
    /// <summary>
    /// Samples every key and 61 evenly spaced times. <see cref="EdgeStretchMetrics.Maximum"/> is the
    /// largest animated/rest edge-length ratio anywhere in the clip; the percentile and count are
    /// the worst values in any one frame. Measuring those per frame avoids combining a left seam at
    /// one time with a right seam at another into a broad tear that never actually appears.
    /// </summary>
    public static EdgeStretchMetrics Measure(ModelDocument document)
    {
        if (document.SkeletalAnimations.Count != 1 || document.Skins.Count != 1)
        {
            throw new InvalidOperationException("Expected one skeletal animation and one skin.");
        }

        var clip = document.SkeletalAnimations[0];
        var skin = document.Skins[0];
        var parent = ParentIndices(document);
        var times = Enumerable.Range(0, 61).Select(i => clip.Duration * i / 60f)
            .Concat(clip.Tracks.SelectMany(static track => track.Times))
            .Concat(clip.MatrixTracks.SelectMany(static track => track.Times))
            .Distinct()
            .Order()
            .ToArray();
        var measured = new List<(ModelPrimitive Primitive, IReadOnlyList<ModelVertexSkin> Bindings,
            (int A, int B, float BindLength)[] Edges)>();
        foreach (var primitive in document.Meshes.SelectMany(static mesh => mesh.Primitives))
        {
            if (primitive.VertexSkin is not { } bindings)
            {
                continue;
            }

            var edges = Edges(primitive.Indices)
                .Select(edge => (edge.A, edge.B, BindLength: Vector3.Distance(
                    primitive.Vertices[edge.A].Position, primitive.Vertices[edge.B].Position)))
                .Where(static edge => edge.BindLength > 1e-5f)
                .ToArray();
            measured.Add((primitive, bindings, edges));
        }

        var edgeCount = measured.Sum(static item => item.Edges.Length);
        if (edgeCount == 0)
        {
            throw new InvalidOperationException("The animated model has no measurable skinned edges.");
        }

        var maximum = 0f;
        var worstFrameP99 = 0f;
        var worstFrameOverThree = 0;
        foreach (var time in times)
        {
            var world = WorldTransforms(document, clip, parent, time);
            var frameRatios = new List<float>(edgeCount);
            foreach (var (primitive, bindings, edges) in measured)
            {
                var deformed = Deform(primitive, bindings, skin, world);
                foreach (var edge in edges)
                {
                    var ratio = Vector3.Distance(deformed[edge.A], deformed[edge.B]) / edge.BindLength;
                    maximum = MathF.Max(maximum, ratio);
                    frameRatios.Add(ratio);
                }
            }

            frameRatios.Sort();
            worstFrameP99 = MathF.Max(worstFrameP99,
                frameRatios[(int)MathF.Floor((frameRatios.Count - 1) * 0.99f)]);
            worstFrameOverThree = Math.Max(
                worstFrameOverThree, frameRatios.Count(static ratio => ratio > 3f));
        }

        return new EdgeStretchMetrics(maximum, worstFrameP99, edgeCount, worstFrameOverThree);
    }

    /// <summary>
    /// Measures absolute edge-length change against the model's own edge scale. Unlike a per-edge
    /// ratio, this cannot turn motion across an almost-zero seam into an arbitrarily large result.
    /// A broad score of one means the worst frame's 99th-percentile length change equals the bind
    /// mesh's 99th-percentile edge length; the maximum score uses the longest bind edge.
    /// </summary>
    public static ScaleAwareEdgeChangeMetrics MeasureScaleAware(ModelDocument document)
    {
        if (document.SkeletalAnimations.Count != 1 || document.Skins.Count != 1)
        {
            throw new InvalidOperationException("Expected one skeletal animation and one skin.");
        }

        var clip = document.SkeletalAnimations[0];
        var skin = document.Skins[0];
        var parent = ParentIndices(document);
        var times = Enumerable.Range(0, 61).Select(i => clip.Duration * i / 60f)
            .Concat(clip.Tracks.SelectMany(static track => track.Times))
            .Concat(clip.MatrixTracks.SelectMany(static track => track.Times))
            .Distinct()
            .Order()
            .ToArray();
        var measured = new List<(ModelPrimitive Primitive, IReadOnlyList<ModelVertexSkin> Bindings,
            (int A, int B, float BindLength)[] Edges)>();
        foreach (var primitive in document.Meshes.SelectMany(static mesh => mesh.Primitives))
        {
            if (primitive.VertexSkin is not { } bindings)
            {
                continue;
            }

            var edges = Edges(primitive.Indices)
                .Select(edge => (edge.A, edge.B, BindLength: Vector3.Distance(
                    primitive.Vertices[edge.A].Position, primitive.Vertices[edge.B].Position)))
                .ToArray();
            measured.Add((primitive, bindings, edges));
        }

        var bindLengths = measured.SelectMany(static item => item.Edges)
            .Select(static edge => edge.BindLength)
            .Order()
            .ToArray();
        if (bindLengths.Length == 0 || bindLengths[^1] <= 0)
        {
            throw new InvalidOperationException("The animated model has no measurable skinned edges.");
        }

        var bindP99 = bindLengths[(int)MathF.Floor((bindLengths.Length - 1) * 0.99f)];
        if (bindP99 <= 0)
        {
            throw new InvalidOperationException(
                "The animated model's 99th-percentile bind edge has zero length.");
        }

        var worstFrameP99Change = 0f;
        var maximumChange = 0f;
        foreach (var time in times)
        {
            var world = WorldTransforms(document, clip, parent, time);
            var frameChanges = new List<float>(bindLengths.Length);
            foreach (var (primitive, bindings, edges) in measured)
            {
                var deformed = Deform(primitive, bindings, skin, world);
                foreach (var edge in edges)
                {
                    var animatedLength = Vector3.Distance(deformed[edge.A], deformed[edge.B]);
                    var change = MathF.Abs(animatedLength - edge.BindLength);
                    maximumChange = MathF.Max(maximumChange, change);
                    frameChanges.Add(change);
                }
            }

            frameChanges.Sort();
            worstFrameP99Change = MathF.Max(
                worstFrameP99Change,
                frameChanges[(int)MathF.Floor((frameChanges.Count - 1) * 0.99f)]);
        }

        return new ScaleAwareEdgeChangeMetrics(
            worstFrameP99Change / bindP99,
            maximumChange / bindLengths[^1],
            bindLengths.Length);
    }

    private static int[] ParentIndices(ModelDocument document)
    {
        var parent = Enumerable.Repeat(-1, document.Nodes.Count).ToArray();
        for (var node = 0; node < document.Nodes.Count; node++)
        {
            foreach (var child in document.Nodes[node].ChildNodeIndices)
            {
                if ((uint)child < (uint)parent.Length)
                {
                    parent[child] = node;
                }
            }
        }

        return parent;
    }

    private static (int A, int B)[] Edges(int[] indices)
    {
        var edges = new HashSet<(int A, int B)>();
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            Add(indices[i], indices[i + 1]);
            Add(indices[i + 1], indices[i + 2]);
            Add(indices[i + 2], indices[i]);
        }

        return [.. edges];

        void Add(int a, int b) => edges.Add(a < b ? (a, b) : (b, a));
    }

    private static Matrix4x4[] WorldTransforms(
        ModelDocument document, ModelSkeletalAnimation clip, int[] parent, float time)
    {
        var local = document.Nodes.Select(NodeLocal).ToArray();
        var animated = document.Nodes.Select(static node => node.LocalTrs).ToArray();
        foreach (var track in clip.Tracks)
        {
            if ((uint)track.NodeIndex >= (uint)animated.Length || animated[track.NodeIndex] is not { } value)
            {
                continue;
            }

            if (track.Translations is { } translations)
            {
                value = value with { Translation = Sample(track.Times, translations, time) };
            }

            if (track.Rotations is { } rotations)
            {
                value = value with { Rotation = Sample(track.Times, rotations, time) };
            }

            if (track.Scales is { } scales)
            {
                value = value with { Scale = Sample(track.Times, scales, time) };
            }

            animated[track.NodeIndex] = value;
            local[track.NodeIndex] = Compose(value);
        }

        foreach (var track in clip.MatrixTracks)
        {
            if ((uint)track.NodeIndex < (uint)local.Length)
            {
                local[track.NodeIndex] = SampleMatrix(track, time);
            }
        }

        var world = new Matrix4x4[document.Nodes.Count];
        var complete = new bool[document.Nodes.Count];
        for (var node = 0; node < world.Length; node++)
        {
            Resolve(node);
        }

        return world;

        Matrix4x4 Resolve(int node)
        {
            if (!complete[node])
            {
                world[node] = parent[node] >= 0 ? local[node] * Resolve(parent[node]) : local[node];
                complete[node] = true;
            }

            return world[node];
        }
    }

    private static Vector3[] Deform(
        ModelPrimitive primitive,
        IReadOnlyList<ModelVertexSkin> bindings,
        ModelSkin skin,
        Matrix4x4[] world)
    {
        var deformed = new Vector3[primitive.Vertices.Length];
        for (var vertex = 0; vertex < deformed.Length; vertex++)
        {
            var source = primitive.Vertices[vertex].Position;
            var binding = bindings[vertex];
            for (var influence = 0; influence < 4; influence++)
            {
                var weight = Component(binding.Weights, influence);
                if (weight <= 0f)
                {
                    continue;
                }

                var joint = (int)Component(binding.Joints, influence);
                var node = skin.JointNodeIndices[joint];
                deformed[vertex] += Vector3.Transform(
                    source, skin.InverseBindMatrices[joint] * world[node]) * weight;
            }
        }

        return deformed;
    }

    private static Matrix4x4 NodeLocal(ModelNode node) =>
        node.LocalTrs is { } trs ? Compose(trs) : node.Transform;

    private static Matrix4x4 Compose(ModelTrs value) =>
        Matrix4x4.CreateScale(value.Scale) * Matrix4x4.CreateFromQuaternion(value.Rotation) *
        Matrix4x4.CreateTranslation(value.Translation);

    private static Quaternion Sample(IReadOnlyList<float> times, IReadOnlyList<Quaternion> values, float time)
    {
        var (before, after, amount) = Segment(times, values.Count, time);
        return Quaternion.Normalize(Quaternion.Slerp(values[before], values[after], amount));
    }

    private static Vector3 Sample(IReadOnlyList<float> times, IReadOnlyList<Vector3> values, float time)
    {
        var (before, after, amount) = Segment(times, values.Count, time);
        return Vector3.Lerp(values[before], values[after], amount);
    }

    /// <summary>
    /// Samples an authored matrix without decomposition. <see cref="ModelKeyframeInterpolation.StepNext"/>
    /// deliberately follows Granny's degree-zero convention: a time exactly on a knot selects the
    /// following control, unless it is the final knot.
    /// </summary>
    internal static Matrix4x4 SampleMatrix(ModelMatrixTrack track, float time)
    {
        if (track.Times.Count == 0 || track.Matrices.Count != track.Times.Count)
        {
            throw new InvalidOperationException(
                "A matrix track must have one matrix for every authored knot.");
        }

        var after = NextKnot(track.Times, time);
        if (track.Interpolation == ModelKeyframeInterpolation.StepNext ||
            track.Matrices.Count == 1)
        {
            return track.Matrices[after];
        }

        if (track.Interpolation != ModelKeyframeInterpolation.Linear)
        {
            throw new InvalidOperationException(
                $"Unsupported matrix interpolation {track.Interpolation}.");
        }

        var before = after == 0 ? 0 : after - 1;
        double start = track.Times[before];
        double end = track.Times[after];
        var amount = end > start ? (time - start) / (end - start) : 0;
        return LerpElements(track.Matrices[before], track.Matrices[after], amount);
    }

    private static int NextKnot(IReadOnlyList<float> times, float time)
    {
        var low = 0;
        var high = times.Count - 1;
        while (low < high)
        {
            var middle = (low + high) >> 1;
            if (times[middle] > time)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        return low;
    }

    private static Matrix4x4 LerpElements(
        Matrix4x4 before, Matrix4x4 after, double amount)
    {
        return new Matrix4x4(
            Lerp(before.M11, after.M11), Lerp(before.M12, after.M12),
            Lerp(before.M13, after.M13), Lerp(before.M14, after.M14),
            Lerp(before.M21, after.M21), Lerp(before.M22, after.M22),
            Lerp(before.M23, after.M23), Lerp(before.M24, after.M24),
            Lerp(before.M31, after.M31), Lerp(before.M32, after.M32),
            Lerp(before.M33, after.M33), Lerp(before.M34, after.M34),
            Lerp(before.M41, after.M41), Lerp(before.M42, after.M42),
            Lerp(before.M43, after.M43), Lerp(before.M44, after.M44));

        float Lerp(float left, float right) =>
            (float)((left * (1 - amount)) + (right * amount));
    }

    private static (int Before, int After, float Amount) Segment(
        IReadOnlyList<float> times, int valueCount, float time)
    {
        if (valueCount <= 1 || times.Count <= 1 || time <= times[0])
        {
            return (0, 0, 0f);
        }

        var last = Math.Min(times.Count, valueCount) - 1;
        for (var i = 1; i <= last; i++)
        {
            if (time <= times[i])
            {
                var span = times[i] - times[i - 1];
                return (i - 1, i, span > 0f ? (time - times[i - 1]) / span : 0f);
            }
        }

        return (last, last, 0f);
    }

    private static float Component(Vector4 value, int index) => index switch
    {
        0 => value.X,
        1 => value.Y,
        2 => value.Z,
        _ => value.W,
    };
}
