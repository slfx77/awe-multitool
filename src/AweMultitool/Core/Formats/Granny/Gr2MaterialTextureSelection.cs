// SPDX-License-Identifier: 0BSD
using System.Collections.ObjectModel;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Records one bounded material-texture selection without decoding or owning the borrowed source.</summary>
/// <remarks>Generic selection preserves the existing reader policy. LCP selection reproduces the retained
/// Granny 2.4.0.10 type-2 lookup evidence, not a general interpretation of every game's material state.</remarks>
internal sealed class Gr2MaterialTextureSelection
{
    internal const string GenericPolicy = "awt.gr2.generic-diffuse-v1";
    internal const string LcpType2Policy = "awt.gr2.lcp-2.4.0.10-type2-v1";
    internal const int MaximumEntries = 65_536;
    internal const int MaximumUsageBytes = 65_536;
    internal const int MaximumCachedPathEntries = 65_536;
    private readonly Gr2Object? _textureOwner;

    /// <summary>Retains a borrowed result and an independently owned path of original map occurrence indices.</summary>
    private Gr2MaterialTextureSelection(string policyId, Gr2Object? texture, Gr2Object? owner,
        int[] mapOccurrences, int cycleCount, int pathOffset = 0)
    {
        PolicyId = policyId;
        Texture = texture;
        TextureMaterialAddress = owner?.Address;
        TextureMaterialTypeAddress = owner?.Type.Address;
        _textureOwner = owner;
        MapOccurrences = new ReadOnlyCollection<int>(new ArraySegment<int>(mapOccurrences, pathOffset,
            mapOccurrences.Length - pathOffset));
        CycleCount = cycleCount;
    }

    /// <summary>Gets the invariant interpreted policy, including its qualified source revision.</summary>
    internal string PolicyId { get; }
    /// <summary>Gets the borrowed selected texture, or null when no admitted map supplies one.</summary>
    internal Gr2Object? Texture { get; }
    /// <summary>Gets the original material containing the selected direct Texture member.</summary>
    internal Gr2Address? TextureMaterialAddress { get; }
    /// <summary>Gets that material's schema identity, independent of its display name.</summary>
    internal Gr2Address? TextureMaterialTypeAddress { get; }
    /// <summary>Gets root-to-leaf Maps occurrence indices; empty identifies a direct root texture or no result.</summary>
    internal IReadOnlyList<int> MapOccurrences { get; }
    /// <summary>Gets the number of active-path cycles suppressed by the generic compatibility policy.</summary>
    internal int CycleCount { get; }

    /// <summary>Selects the existing direct-first, recursively filtered generic diffuse interpretation.</summary>
    /// <param name="material">Borrowed original material.</param><param name="cancellationToken">Cancels before and during traversal.</param>
    /// <returns>The selected identity, occurrence path and any suppressed cycle count.</returns>
    /// <exception cref="NotSupportedException">Traversal or usage storage exceeds its bounded domain.</exception>
    /// <exception cref="InvalidDataException">A source reference or member is malformed.</exception>
    /// <exception cref="OperationCanceledException">Selection is canceled.</exception>
    internal static Gr2MaterialTextureSelection SelectGenericDiffuse(Gr2Object material, CancellationToken cancellationToken) =>
        Select(material, false, MaximumEntries, cancellationToken);

    /// <summary>Retains the original reader's successful descendant cache across materials in one source tree.</summary>
    /// <param name="material">The next borrowed root material.</param>
    /// <param name="successfulCache">Caller-owned positive results for this exact source tree; never shared between models.</param>
    /// <param name="cancellationToken">Cancellation during traversal and cache publication.</param>
    /// <returns>The completed cached or newly selected interpretation; negative results are not cached.</returns>
    /// <exception cref="ArgumentException">A consulted cached result belongs to another source or policy.</exception>
    /// <exception cref="NotSupportedException">Traversal or aggregate cache storage exceeds its allowance.</exception>
    /// <exception cref="InvalidDataException">Source references or members are malformed.</exception>
    /// <exception cref="OperationCanceledException">Selection is canceled.</exception>
    internal static Gr2MaterialTextureSelection SelectGenericDiffuse(Gr2Object material,
        Gr2MaterialTextureCache successfulCache, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(successfulCache);
        var entries = 0;
        var cycles = 0;
        return FindTexture(material, true, MaximumEntries, ref entries, ref cycles, successfulCache, cancellationToken);
    }

    /// <summary>Selects the recorded LCP type-2 map, using source order and unfiltered textured descendants.</summary>
    /// <param name="material">Borrowed original material from a caller-established matching engine context.</param>
    /// <param name="cancellationToken">Cancels before and during traversal.</param>
    /// <returns>The exact map occurrence path and texture, or an explicit absent selection.</returns>
    /// <exception cref="NotSupportedException">A cycle has no qualified engine result, or a traversal/storage bound is exceeded.</exception>
    /// <exception cref="InvalidDataException">A source reference or member is malformed.</exception>
    /// <exception cref="OperationCanceledException">Selection is canceled.</exception>
    internal static Gr2MaterialTextureSelection SelectLcpType2(Gr2Object material, CancellationToken cancellationToken) =>
        Select(material, true, MaximumEntries, cancellationToken);

    /// <summary>Runs either declared interpretation with an explicit bounded source-work allowance.</summary>
    /// <param name="material">The borrowed root; the selected texture remains valid only while its type tree is retained.</param>
    /// <param name="lcpType2">True only for the caller-established LCP helper; false preserves generic compatibility.</param>
    /// <param name="maximumEntries">Positive combined allowance for visited material and map occurrences.</param>
    /// <param name="cancellationToken">Cancels every material, map and member walk.</param>
    /// <returns>A complete result; no partial selection escapes refusal or cancellation.</returns>
    /// <exception cref="ArgumentNullException">The material is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The allowance is outside one through 65,536.</exception>
    /// <exception cref="NotSupportedException">An unqualified cycle or a bounded source-work/storage refusal occurs.</exception>
    /// <exception cref="InvalidDataException">A referenced member, pointer or source string is malformed.</exception>
    /// <exception cref="OperationCanceledException">Selection is canceled.</exception>
    internal static Gr2MaterialTextureSelection Select(Gr2Object material, bool lcpType2,
        int maximumEntries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumEntries, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumEntries, MaximumEntries);
        cancellationToken.ThrowIfCancellationRequested();
        var entries = 0;
        var cycles = 0;
        if (!lcpType2)
        {
            return FindTexture(material, true, maximumEntries, ref entries, ref cycles, null, cancellationToken);
        }

        Reserve(ref entries, maximumEntries, cancellationToken);
        var maps = Member(material, "Maps", cancellationToken)?.ReadObjects();
        if (maps is not null)
        {
            for (var index = 0; index < maps.Count; index++)
            {
                Reserve(ref entries, maximumEntries, cancellationToken);
                var map = maps[index];
                if (map is null || Member(map, "Map", cancellationToken)?.ReadObject() is not { } child) continue;
                // The original helper looks for a textured descendant before checking this parent's Usage.
                var found = FindTexture(child, false, maximumEntries, ref entries, ref cycles, null, cancellationToken);
                if (found.Texture is null || !MatchesUsage(map, true, cancellationToken)) continue;
                var path = new int[found.MapOccurrences.Count + 1];
                path[0] = index;
                for (var step = 0; step < found.MapOccurrences.Count; step++) path[step + 1] = found.MapOccurrences[step];
                return new(LcpType2Policy, found.Texture, found._textureOwner, path, 0);
            }
        }
        return new(LcpType2Policy, null, null, [], 0);
    }

    /// <summary>Finds the first direct texture with bounded iterative traversal and the policy's original cache/cycle identity.</summary>
    /// <param name="root">The borrowed root of this descendant search.</param>
    /// <param name="filterUsage">Whether each traversed edge must retain the generic diffuse usage.</param>
    /// <param name="maximumEntries">The shared operation allowance.</param><param name="entries">Combined charged source occurrences.</param>
    /// <param name="cycles">Suppressed compatibility cycles; an LCP cycle throws instead.</param>
    /// <param name="cache">Optional source-local generic successes, including completed descendants.</param>
    /// <param name="token">Cancellation checked at each bounded step.</param>
    /// <returns>The first texture and its owner/path, or an explicit absent selection.</returns>
    private static Gr2MaterialTextureSelection FindTexture(Gr2Object root,
        bool filterUsage, int maximumEntries, ref int entries, ref int cycles,
        Gr2MaterialTextureCache? cache, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Cached(root, cache) is { } existing) return existing;
        Reserve(ref entries, maximumEntries, token);
        var policy = filterUsage ? GenericPolicy : LcpType2Policy;
        if (Member(root, "Texture", token)?.ReadObject() is { } direct)
            return Complete(root, new(policy, direct, root, [], cycles), [], [], cache, 0, token);
        var rootMaps = Member(root, "Maps", token)?.ReadObjects();
        if (rootMaps is null) return new(policy, null, null, [], cycles);
        var active = new HashSet<(Gr2Address, Gr2Address)> { (root.Address, filterUsage ? default : root.Type.Address) };
        var frames = new Stack<(Gr2Object Material, Gr2ObjectList Maps, int Index)>();
        frames.Push((root, rootMaps, 0));
        var path = new List<int>();
        while (frames.TryPop(out var frame))
        {
            token.ThrowIfCancellationRequested();
            if (frame.Index >= frame.Maps.Count)
            {
                active.Remove((frame.Material.Address, filterUsage ? default : frame.Material.Type.Address));
                if (path.Count > 0) path.RemoveAt(path.Count - 1);
                continue;
            }
            frames.Push((frame.Material, frame.Maps, frame.Index + 1));
            Reserve(ref entries, maximumEntries, token);
            var map = frame.Maps[frame.Index];
            if (map is null || filterUsage && !MatchesUsage(map, false, token) ||
                Member(map, "Map", token)?.ReadObject() is not { } child) continue;
            // The previous recursive reader consulted its positive cache before its active-path guard.
            if (Cached(child, cache) is { } cached)
                return Complete(child, cached, frames, [.. path, frame.Index], cache, cycles, token);
            var identity = (child.Address, filterUsage ? default : child.Type.Address);
            if (!active.Add(identity))
            {
                if (!filterUsage)
                    throw new NotSupportedException("The LCP material texture helper has no qualified result for a cyclic map graph.");
                cycles++;
                continue;
            }
            Reserve(ref entries, maximumEntries, token);
            if (Member(child, "Texture", token)?.ReadObject() is { } texture)
                return Complete(child, new(policy, texture, child, [], cycles), frames, [.. path, frame.Index], cache, 0, token);
            var childMaps = Member(child, "Maps", token)?.ReadObjects();
            if (childMaps is null)
            {
                active.Remove(identity);
                continue;
            }
            path.Add(frame.Index);
            frames.Push((child, childMaps, 0));
        }
        return new(policy, null, null, [], cycles);
    }

    /// <summary>Reads only a successful same-tree generic cache entry; absent outcomes remain uncached.</summary>
    /// <param name="material">The next original material occurrence.</param><param name="cache">Source-local generic successes.</param>
    /// <returns>The cached result, or null without changing the cache.</returns>
    private static Gr2MaterialTextureSelection? Cached(Gr2Object material,
        Gr2MaterialTextureCache? cache)
    {
        if (cache is null || !cache.TryGetValue(material.Address, out var result)) return null;
        if (result is null || result.PolicyId != GenericPolicy || result.Texture is null ||
            !ReferenceEquals(result.Texture.Tree, material.Tree))
            throw new ArgumentException("Material texture caches require successful generic results from the same source tree.", nameof(cache));
        return result;
    }

    /// <summary>Publishes all successfully completed ancestors as read-only slices of one bounded path array.</summary>
    /// <param name="leaf">The direct or cached material finishing this traversal.</param>
    /// <param name="selected">Its positive result with a relative path.</param>
    /// <param name="frames">Active ancestors, enumerated nearest-to-root in stack order.</param>
    /// <param name="prefix">Root-to-leaf map occurrences, excluding the selected cached tail.</param>
    /// <param name="cache">Optional original-reader positive cache for this source.</param>
    /// <param name="precedingCycles">Newly suppressed cycles before reusing an older cached selection.</param>
    /// <param name="token">Cancellation while preparing bounded cache publication.</param>
    /// <returns>The complete root-relative selection, retaining the same texture and source owner.</returns>
    private static Gr2MaterialTextureSelection Complete(Gr2Object leaf, Gr2MaterialTextureSelection selected,
        IEnumerable<(Gr2Object Material, Gr2ObjectList Maps, int Index)> frames, int[] prefix,
        Gr2MaterialTextureCache? cache, int precedingCycles, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var path = new int[checked(prefix.Length + selected.MapOccurrences.Count)];
        prefix.CopyTo(path, 0);
        for (var index = 0; index < selected.MapOccurrences.Count; index++) path[prefix.Length + index] = selected.MapOccurrences[index];
        var cycleCount = checked(precedingCycles + selected.CycleCount);
        var result = new Gr2MaterialTextureSelection(selected.PolicyId, selected.Texture, selected._textureOwner, path, cycleCount);
        if (cache is null) return result;
        var ancestors = frames.Reverse().Select(static frame => frame.Material).Append(leaf).ToArray();
        var added = ancestors.Count(material => !cache.ContainsKey(material.Address));
        cache.Admit(added, path.Length);
        var newPathEntries = path.Length;
        for (var index = 0; index < ancestors.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            if (cache.ContainsKey(ancestors[index].Address)) continue;
            cache.Add(ancestors[index].Address, new Gr2MaterialTextureSelection(GenericPolicy, selected.Texture,
                selected._textureOwner, path, cycleCount, index), newPathEntries);
            newPathEntries = 0;
        }
        return result;
    }

    /// <summary>Matches source usage bytes through the explicitly selected comparison and alias policy.</summary>
    /// <param name="map">Borrowed map occurrence whose Usage may be absent.</param>
    /// <param name="lcpType2">Whether to use the three ASCII-folded type-2 aliases instead of generic comparison.</param>
    /// <param name="token">Cancellation before member and string work.</param>
    /// <returns>Whether the complete, untrimmed usage matches this policy.</returns>
    private static bool MatchesUsage(Gr2Object map, bool lcpType2, CancellationToken token)
    {
        var member = Member(map, "Usage", token);
        if (member is null) return false;
        if (member.Definition.Type != Gr2MemberType.String)
            throw new InvalidDataException("Granny material map Usage is not a source string.");
        var file = map.Tree.File;
        if (file.ReadPointer(member.Address) is not { } address) return false;
        if (!file.Contains(address, 1)) throw new InvalidDataException("Granny material map usage points outside its source section.");
        var remaining = file.Sections[address.Section].Data.Span[address.Offset..];
        var length = remaining[..Math.Min(remaining.Length, MaximumUsageBytes + 1)].IndexOf((byte)0);
        if (length < 0)
        {
            if (remaining.Length > MaximumUsageBytes)
                throw new NotSupportedException("Granny material map usage exceeds 65,536 source bytes.");
            throw new InvalidDataException("Granny material map usage has no source terminator.");
        }
        token.ThrowIfCancellationRequested();
        var usage = member.ReadString();
        return lcpType2
            ? AsciiEquals(usage, "color") || AsciiEquals(usage, "diffuse color") || AsciiEquals(usage, "basecolor")
            : string.Equals(usage, "color", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(usage, "Diffuse Color", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Applies only the original helper's ASCII A-Z folding, leaving every other source character unchanged.</summary>
    /// <param name="value">Decoded source bytes, or null.</param><param name="lower">The exact lowercase ASCII alias.</param>
    /// <returns>Whether the lengths and all folded characters match.</returns>
    private static bool AsciiEquals(string? value, string lower)
    {
        if (value is null || value.Length != lower.Length) return false;
        for (var index = 0; index < value.Length; index++)
        {
            var item = value[index];
            if (item is >= 'A' and <= 'Z') item = (char)(item + ('a' - 'A'));
            if (item != lower[index]) return false;
        }
        return true;
    }

    /// <summary>Finds the first exact schema member without replacing malformed accessors with absent values.</summary>
    /// <param name="source">The borrowed typed source object.</param><param name="name">Exact ordinal member name.</param>
    /// <param name="token">Cancellation observed for every source declaration.</param><returns>The first member, or null.</returns>
    private static Gr2ObjectMember? Member(Gr2Object source, string name, CancellationToken token)
    {
        for (var index = 0; index < source.Members.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            if (string.Equals(source.Type.Members[index].Name, name, StringComparison.Ordinal)) return source.Members[index];
        }
        return null;
    }

    /// <summary>Charges one source occurrence before traversal, refusing excessive work instead of returning partial art.</summary>
    /// <param name="entries">The shared consumed work counter.</param><param name="maximumEntries">Inclusive operation allowance.</param>
    /// <param name="token">Cancellation observed before charging or allocating traversal state.</param>
    private static void Reserve(ref int entries, int maximumEntries, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (entries >= maximumEntries)
            throw new NotSupportedException("Granny material texture selection exceeds its source-occurrence allowance.");
        entries++;
    }
}
