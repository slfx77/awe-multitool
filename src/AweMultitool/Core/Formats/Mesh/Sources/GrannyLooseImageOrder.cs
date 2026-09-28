// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Mirrors LooseImageIndex's directory walk over virtual source metadata rather than filesystem paths.</summary>
/// <remarks>Direct png files precede direct root files. Remaining directories are yielded in sorted sibling order,
/// then their descendants follow the existing LIFO walk; nested png files receive no extra preference.</remarks>
internal static class GrannyLooseImageOrder
{
    /// <summary>Excludes the same installer/build directory names at every descendant level.</summary>
    internal static bool Includes(string path)
    {
        var segments = path.Split('/');
        for (var index = 0; index < segments.Length - 1; index++)
            if (segments[index].ToUpperInvariant() is "AUTORUN" or "DIRECTX" or "_SETUP" or "REDIST" or "BIN" or "OBJ") return false;
        return true;
    }

    /// <summary>Orders an already bounded admitted catalog using the maintained physical walk's exact precedence.</summary>
    /// <param name="items">Source occurrences already admitted inside the optional root.</param>
    /// <param name="token">Cancels metadata grouping and directory traversal.</param>
    /// <param name="root">Optional normalized virtual directory prefix, including its trailing separator.</param>
    internal static IReadOnlyList<ModelSourceItem> Order(IReadOnlyList<ModelSourceItem> items, CancellationToken token,
        string root = "")
    {
        var files = new Dictionary<string, List<ModelSourceItem>>(StringComparer.Ordinal);
        var children = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();
            var path = item.Reference.Path[root.Length..];
            var end = path.LastIndexOf('/');
            var folder = end < 0 ? string.Empty : path[..end];
            if (!files.TryGetValue(folder, out var group))
            {
                group = [];
                files.Add(folder, group);
            }
            group.Add(item);
            for (var current = folder; current.Length > 0;)
            {
                end = current.LastIndexOf('/');
                var parent = end < 0 ? string.Empty : current[..end];
                if (!children.TryGetValue(parent, out var peers))
                {
                    if (children.Count == 65536) throw new NotSupportedException("Granny loose-image hierarchy exceeds 65,536 directories.");
                    peers = new SortedSet<string>(Comparer<string>.Create(ComparePaths));
                    children.Add(parent, peers);
                }
                peers.Add(current);
                current = parent;
            }
        }
        var result = new List<ModelSourceItem>(items.Count);
        foreach (var pair in files) pair.Value.Sort(static (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Reference.Path, right.Reference.Path));
        foreach (var pair in files.Where(pair => pair.Key.Equals("png", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(pair => pair.Key, StringComparer.Ordinal)) result.AddRange(pair.Value);
        if (files.TryGetValue(string.Empty, out var rootFiles)) result.AddRange(rootFiles);
        var pending = new Stack<string>();
        pending.Push(string.Empty);
        while (pending.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            if (!children.TryGetValue(pending.Pop(), out var peers)) continue;
            foreach (var child in peers)
            {
                token.ThrowIfCancellationRequested();
                pending.Push(child);
                if (!child.Equals("png", StringComparison.OrdinalIgnoreCase) && files.TryGetValue(child, out var group))
                    result.AddRange(group);
            }
        }
        return result;
    }

    /// <summary>Preserves the physical walk's case-insensitive order while retaining distinct case-sensitive virtual directories.</summary>
    private static int ComparePaths(string left, string right)
    {
        var order = StringComparer.OrdinalIgnoreCase.Compare(left, right);
        return order == 0 ? StringComparer.Ordinal.Compare(left, right) : order;
    }
}
