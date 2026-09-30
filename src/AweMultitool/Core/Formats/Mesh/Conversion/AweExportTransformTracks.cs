using System.Numerics;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Maps ordinary AWE keys and retained source curves to shared transform channels.</summary>
internal static class AweExportTransformTracks
{
    /// <summary>Retains typed source curves and coalesces ordinary keys, keeping the last value at each exact timestamp.</summary>
    /// <param name="source">The complete source clip, borrowed without changing tracks, arrays or duration.</param>
    /// <param name="cancellationToken">Cancellation observed while copying, ordering and emitting keys.</param>
    /// <param name="retainedExportNodes">Optional original node identities present in the retained export tree.
    /// Tracks outside this set are skipped before any key or component data is read; null retains every source target.</param>
    /// <returns>Channels in first-component encounter order, retaining immutable source payloads or owned ascending linear keys.</returns>
    /// <exception cref="InvalidDataException">A retained source curve conflicts with another channel on the same target.</exception>
    /// <remarks>Each component consumes the shorter of its value and time arrays, matching the retained curve
    /// writer. Missing and empty components add no keys. Retained source curves bypass ordinary key coalescing.
    /// Matrix channels never enter this conversion.</remarks>
    internal static List<SceneTransformTrack> Create(ModelSkeletalAnimation source, CancellationToken cancellationToken,
        IReadOnlySet<int>? retainedExportNodes = null)
    {
        var channels = new Dictionary<(int Node, SceneTransformProperty Property), List<(float Time, Vector4 Value)>>();
        var sourceCurves = new Dictionary<int, SceneGrannyCurve>();
        foreach (var track in source.Tracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (retainedExportNodes is not null && !retainedExportNodes.Contains(track.NodeIndex)) continue;
            if (track.TranslationCurve is { } sourceCurve)
            {
                if (channels.ContainsKey((track.NodeIndex, SceneTransformProperty.Translation)))
                    throw new InvalidDataException("A retained translation curve cannot merge with another channel on the same node.");
                channels.Add((track.NodeIndex, SceneTransformProperty.Translation), []);
                sourceCurves.Add(track.NodeIndex, sourceCurve);
            }
            else
            {
                if (sourceCurves.ContainsKey(track.NodeIndex) && track.Translations is { Count: > 0 } && track.Times.Count > 0)
                    throw new InvalidDataException("A retained translation curve cannot merge with ordinary translation keys.");
                Append(channels, track.NodeIndex, SceneTransformProperty.Translation, track.Times, track.Translations,
                    static value => new Vector4(value, 0), cancellationToken);
            }
            Append(channels, track.NodeIndex, SceneTransformProperty.Rotation, track.Times, track.Rotations,
                static value => new Vector4(value.X, value.Y, value.Z, value.W), cancellationToken);
            Append(channels, track.NodeIndex, SceneTransformProperty.Scale, track.Times, track.Scales,
                static value => new Vector4(value, 0), cancellationToken);
        }
        var result = new List<SceneTransformTrack>(channels.Count);
        foreach (var (target, keys) in channels)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (target.Property == SceneTransformProperty.Translation && sourceCurves.TryGetValue(target.Node, out var curve))
            {
                result.Add(new SceneTransformTrack(target.Node, target.Property, [], [], SceneInterpolation.Granny, grannyCurve: curve));
                continue;
            }
            var times = new float[keys.Count];
            for (var index = 0; index < times.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                times[index] = keys[index].Time;
            }
            var order = SceneKeyOrder.LastAtEachTime(times, cancellationToken);
            var stride = target.Property == SceneTransformProperty.Rotation ? 4 : 3;
            var values = new float[checked(order.Count * stride)];
            var orderedTimes = new float[order.Count];
            for (var index = 0; index < order.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var key = keys[order[index]];
                orderedTimes[index] = key.Time;
                values[index * stride] = key.Value.X;
                values[index * stride + 1] = key.Value.Y;
                values[index * stride + 2] = key.Value.Z;
                if (stride == 4) values[index * stride + 3] = key.Value.W;
            }
            result.Add(new SceneTransformTrack(target.Node, target.Property, orderedTimes, values));
        }
        return result;
    }

    /// <summary>Appends paired source keys in encounter order without padding, interpolation or value changes.</summary>
    /// <typeparam name="T">The source vector or quaternion type.</typeparam>
    /// <param name="channels">Ordered component accumulators owned by the current clip conversion.</param>
    /// <param name="node">The exact source node index.</param>
    /// <param name="property">The standard component receiving these keys.</param>
    /// <param name="times">The source track's shared timestamp array.</param>
    /// <param name="values">A source component array, or null for an absent component.</param>
    /// <param name="convert">Copies the component without normalization or quaternion sign changes.</param>
    /// <param name="cancellationToken">Cancellation observed for each paired key.</param>
    private static void Append<T>(
        Dictionary<(int Node, SceneTransformProperty Property), List<(float Time, Vector4 Value)>> channels,
        int node, SceneTransformProperty property, IReadOnlyList<float> times, IReadOnlyList<T>? values,
        Func<T, Vector4> convert, CancellationToken cancellationToken)
    {
        if (values is null) return;
        var count = Math.Min(times.Count, values.Count);
        if (count == 0) return;
        if (!channels.TryGetValue((node, property), out var keys))
        {
            keys = [];
            channels.Add((node, property), keys);
        }
        for (var index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            keys.Add((times[index], convert(values[index])));
        }
    }
}
