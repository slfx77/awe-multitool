using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Preserves typed source clips and the legacy writer's ordinary name-based skeletal animation policy.</summary>
internal static class AweExportAnimationClips
{
    /// <summary>Merges ordinary clip names while retaining typed source and separately authored morph playback.</summary>
    /// <param name="source">The unmodified application document used for legacy hierarchy and name decisions.</param>
    /// <param name="skeletal">Export-normalized skeletal clips in original source order.</param>
    /// <param name="morph">The separate generated morph clip, or null when no morph geometry exists.</param>
    /// <param name="cancellationToken">Cancellation observed before publication and during all key and hierarchy scans.</param>
    /// <param name="retainLegacyOrder">Whether newly migrated browser output retains toolkit ordering and key-derived standard durations.</param>
    /// <returns>Owned clip ordering with shared immutable channels; native source adaptation must bypass this policy.</returns>
    /// <exception cref="InvalidDataException">A matrix clip name is blank or ambiguous, or normalized channels cannot be merged.</exception>
    /// <remarks>Unique names retain the already adopted shared ordering. Previously ambiguous exports follow the
    /// toolkit's armature preorder and scale/rotation/translation ordering; equal-time standard keys keep the last
    /// source value. Clips containing retained source curves keep their identity and duration instead of being
    /// linearized by name. Morph clips remain independent even when their label matches a skeletal clip.</remarks>
    internal static List<SceneAnimation> Create(LegacyModelDocument source, IReadOnlyList<SceneAnimation> skeletal,
        SceneAnimation? morph, CancellationToken cancellationToken, bool retainLegacyOrder = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var groups = new Dictionary<string, List<SceneAnimation>>(StringComparer.Ordinal);
        foreach (var clip in skeletal)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!groups.TryGetValue(clip.Name, out var group))
            {
                group = [];
                groups.Add(clip.Name, group);
            }
            group.Add(clip);
        }
        foreach (var clip in skeletal)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (clip.MatrixTracks.Count == 0) continue;
            ValidateMatrixName(clip.Name, groups[clip.Name].Count, morph?.Name);
        }
        var ambiguous = groups.Values.Any(static group => group.Count > 1) ||
            (morph is not null && groups.ContainsKey(morph.Name));
        if (!ambiguous && !retainLegacyOrder)
        {
            var unchanged = new List<SceneAnimation>(skeletal.Count + (morph is null ? 0 : 1));
            if (morph is not null) unchanged.Add(morph);
            unchanged.AddRange(skeletal);
            return unchanged;
        }

        var orderedNames = LegacyOrder(source, skeletal, cancellationToken);
        var result = new List<SceneAnimation>(groups.Count + (morph is null ? 0 : 1));
        foreach (var name in orderedNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var group = groups[name];
            if (group.Any(static clip => clip.TransformTracks.Any(static track => track.GrannyCurve is not null)))
            {
                // Source curves retain their clip identity, degree and duration; linear name coalescing cannot represent them.
                result.AddRange(group);
                continue;
            }
            if (retainLegacyOrder && group.All(static clip => clip.MatrixTracks.Count == 0))
            {
                if (group.Any(static clip => clip.TransformTracks.Count > 0)) result.Add(Merge(name, group, cancellationToken));
                continue;
            }
            result.Add(group.Count == 1 ? group[0] : Merge(name, group, cancellationToken));
        }
        if (morph is not null) result.Add(morph);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Preserves matrix-name errors based on authored morph presence before browser projection removes targets.</summary>
    /// <param name="source">The unprojected source whose geometry has already produced nonempty export output.</param>
    /// <param name="cancellationToken">Cancellation checked while counting clips and inspecting morph domains.</param>
    /// <exception cref="InvalidDataException">A matrix name is empty or collides with another skeletal or authored morph clip.</exception>
    internal static void ValidateMatrixNames(LegacyModelDocument source, CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in source.SkeletalAnimations.Select(static clip => clip.Name))
        {
            cancellationToken.ThrowIfCancellationRequested();
            counts[name] = counts.GetValueOrDefault(name) + 1;
        }
        string? morphName = null;
        foreach (var primitive in source.Meshes.SelectMany(static mesh => mesh.Primitives))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (primitive.MorphTargets.Count == 0) continue;
            morphName = source.Animation?.Name ?? "idle";
            break;
        }
        foreach (var clip in source.SkeletalAnimations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (clip.MatrixTracks.Count > 0) ValidateMatrixName(clip.Name, counts[clip.Name], morphName);
        }
    }

    /// <summary>Enforces the retained name-based matrix protocol's single unambiguous clip identity.</summary>
    /// <param name="name">The authored matrix animation label.</param>
    /// <param name="count">Number of skeletal clips carrying the same exact label.</param>
    /// <param name="morphName">The independently authored morph label, or null without morph geometry.</param>
    /// <exception cref="InvalidDataException">The label cannot uniquely identify the matrix clip.</exception>
    private static void ValidateMatrixName(string name, int count, string? morphName)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("A matrix animation clip has no name.");
        if (count != 1 || string.Equals(morphName, name, StringComparison.Ordinal))
            throw new InvalidDataException($"Matrix animation clip name '{name}' is ambiguous in the document.");
    }

    /// <summary>Combines linear component keys with the toolkit's last-authored-value policy.</summary>
    /// <param name="name">The exact shared display name whose standard channels merge.</param>
    /// <param name="clips">Source-ordered export clips carrying this name.</param>
    /// <param name="cancellationToken">Cancellation checked during every copied key.</param>
    /// <returns>A merged standard clip whose duration is determined by emitted keys, as in the legacy writer.</returns>
    /// <exception cref="InvalidDataException">The input carries native-only bases, matrix channels or nonstandard curves.</exception>
    private static SceneAnimation Merge(string name, IReadOnlyList<SceneAnimation> clips, CancellationToken cancellationToken)
    {
        var channels = new Dictionary<(int Node, SceneTransformProperty Property), List<SceneTransformTrack>>();
        foreach (var clip in clips)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (clip.TransformBases.Count != 0 || clip.MatrixTracks.Count != 0 || clip.MorphTracks.Count != 0)
                throw new InvalidDataException("Name-based animation export cannot merge native transform bases or nonstandard channels.");
            foreach (var track in clip.TransformTracks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (track.Interpolation != SceneInterpolation.Linear)
                    throw new InvalidDataException("Name-based animation export requires normalized linear component keys.");
                if (!channels.TryGetValue((track.NodeIndex, track.Property), out var parts))
                {
                    parts = [];
                    channels.Add((track.NodeIndex, track.Property), parts);
                }
                parts.Add(track);
            }
        }
        var tracks = new List<SceneTransformTrack>(channels.Count);
        foreach (var (target, parts) in channels)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stride = target.Property == SceneTransformProperty.Rotation ? 4 : 3;
            var times = new List<float>();
            var values = new List<float>();
            foreach (var part in parts)
            {
                foreach (var time in part.Times)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    times.Add(time);
                }
                foreach (var value in part.Values)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    values.Add(value);
                }
            }
            var order = SceneKeyOrder.LastAtEachTime(times, cancellationToken);
            var orderedTimes = new float[order.Count];
            var orderedValues = new float[checked(order.Count * stride)];
            for (var key = 0; key < order.Count; key++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                orderedTimes[key] = times[order[key]];
                for (var component = 0; component < stride; component++)
                    orderedValues[key * stride + component] = values[order[key] * stride + component];
            }
            tracks.Add(new SceneTransformTrack(target.Node, target.Property, orderedTimes, orderedValues));
        }
        return new SceneAnimation(name, [], transformTracks: tracks);
    }

    /// <summary>Orders emitted names by the retained toolkit's geometry armatures and per-node component traversal.</summary>
    /// <param name="source">Original hierarchy and mesh/skin instances.</param>
    /// <param name="clips">Source-ordered normalized component channels.</param>
    /// <param name="cancellationToken">Cancellation observed during hierarchy, instance and component enumeration.</param>
    /// <returns>Every distinct name once, with sidecar-only clips following the standard channels.</returns>
    private static List<string> LegacyOrder(LegacyModelDocument source, IReadOnlyList<SceneAnimation> clips,
        CancellationToken cancellationToken)
    {
        var children = new List<int>[source.Nodes.Count];
        for (var index = 0; index < children.Length; index++) children[index] = [];
        var rootsByNode = Enumerable.Repeat(-1, source.Nodes.Count).ToArray();
        var declaredChildren = new HashSet<int>();
        foreach (var node in source.Nodes)
            foreach (var child in node.ChildNodeIndices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                declaredChildren.Add(child);
            }
        var roots = source.Scenes.Count > 0
            ? source.Scenes.SelectMany(static scene => scene.RootNodeIndices)
            : Enumerable.Range(0, source.Nodes.Count).Where(index => !declaredChildren.Contains(index));
        foreach (var root in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((uint)root >= (uint)rootsByNode.Length || rootsByNode[root] >= 0) continue;
            var pending = new Stack<(int Node, int NextChild)>();
            rootsByNode[root] = root;
            pending.Push((root, 0));
            while (pending.TryPop(out var frame))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var authored = source.Nodes[frame.Node].ChildNodeIndices;
                if (frame.NextChild == authored.Count) continue;
                pending.Push((frame.Node, frame.NextChild + 1));
                var child = authored[frame.NextChild];
                if ((uint)child >= (uint)rootsByNode.Length || rootsByNode[child] >= 0) continue;
                rootsByNode[child] = root;
                children[frame.Node].Add(child);
                pending.Push((child, 0));
            }
        }
        var armatures = new List<int>();
        var seenArmatures = new HashSet<int>();
        for (var index = 0; index < source.Nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = source.Nodes[index];
            if (rootsByNode[index] < 0 || node.MeshIndex is not { } mesh ||
                (uint)mesh >= (uint)source.Meshes.Count ||
                !source.Meshes[mesh].Primitives.Any(static primitive => primitive.Indices.Length >= 3)) continue;
            var target = index;
            if (node.SkinIndex is { } skin && (uint)skin < (uint)source.Skins.Count)
            {
                var joints = source.Skins[skin].JointNodeIndices;
                if (joints.Length == 0) continue;
                target = joints[0];
            }
            if ((uint)target < (uint)rootsByNode.Length && rootsByNode[target] >= 0 &&
                seenArmatures.Add(rootsByNode[target])) armatures.Add(rootsByNode[target]);
        }
        var names = new List<string>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var componentNames = new Dictionary<(int Node, SceneTransformProperty Property), List<string>>();
        foreach (var clip in clips)
            foreach (var track in clip.TransformTracks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!componentNames.TryGetValue((track.NodeIndex, track.Property), out var labels))
                {
                    labels = [];
                    componentNames.Add((track.NodeIndex, track.Property), labels);
                }
                labels.Add(clip.Name);
            }
        var properties = new[] { SceneTransformProperty.Scale, SceneTransformProperty.Rotation, SceneTransformProperty.Translation };
        foreach (var armature in armatures)
        {
            var pending = new Stack<int>();
            pending.Push(armature);
            while (pending.TryPop(out var node))
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var property in properties)
                {
                    if (!componentNames.TryGetValue((node, property), out var labels)) continue;
                    foreach (var label in labels)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (seenNames.Add(label)) names.Add(label);
                    }
                }
                for (var child = children[node].Count - 1; child >= 0; child--) pending.Push(children[node][child]);
            }
        }
        foreach (var name in clips.Select(static clip => clip.Name))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (seenNames.Add(name)) names.Add(name);
        }
        return names;
    }
}
