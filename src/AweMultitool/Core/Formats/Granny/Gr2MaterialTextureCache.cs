// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owns one source preparation's positive generic selections and monotonic shared-path storage accounting.</summary>
/// <remarks>Each publication charges its one new path array on the first retained result. Ancestor slices
/// share that array and add no path payload; failed or absent selections never enter this cache.</remarks>
internal sealed class Gr2MaterialTextureCache
{
    private readonly Dictionary<Gr2Address, Gr2MaterialTextureSelection> _results = [];
    private int _storedPathEntries;

    /// <summary>Gets the number of successful original material addresses.</summary>
    internal int Count => _results.Count;
    /// <summary>Gets retained integer payload across the distinct successful path publications.</summary>
    internal int StoredPathEntries => _storedPathEntries;
    /// <summary>Returns the selected identity and relative path for an already completed material.</summary>
    internal Gr2MaterialTextureSelection this[Gr2Address address] => _results[address];

    /// <summary>Tests an original address before planning successful ancestor publication.</summary>
    internal bool ContainsKey(Gr2Address address) => _results.ContainsKey(address);

    /// <summary>Looks up positive generic source selection without caching absent results.</summary>
    internal bool TryGetValue(Gr2Address address, out Gr2MaterialTextureSelection result) =>
        _results.TryGetValue(address, out result!);

    /// <summary>Checks a complete pending publication before adding any result or retaining its path storage.</summary>
    /// <param name="newMaterials">Number of previously uncached material addresses.</param>
    /// <param name="pathEntries">Length of the single new shared path array.</param>
    /// <exception cref="NotSupportedException">The source-local material or path payload allowance is exceeded.</exception>
    internal void Admit(int newMaterials, int pathEntries)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(newMaterials);
        ArgumentOutOfRangeException.ThrowIfNegative(pathEntries);
        if (newMaterials > Gr2MaterialTextureSelection.MaximumEntries - Count)
            throw new NotSupportedException("Granny material texture successes exceed 65,536 cached materials.");
        if (pathEntries > Gr2MaterialTextureSelection.MaximumCachedPathEntries - _storedPathEntries)
            throw new NotSupportedException("Granny material texture cache paths exceed 65,536 stored map occurrences.");
    }

    /// <summary>Retains one successful result, charging shared path payload only with its first result.</summary>
    /// <param name="address">Previously uncached original material address.</param>
    /// <param name="result">Positive immutable generic selection borrowing the source tree.</param>
    /// <param name="newPathEntries">The full path-array length for its first result; zero for remaining shared slices.</param>
    /// <exception cref="ArgumentException">The result is absent, has another policy, or its address is already cached.</exception>
    /// <exception cref="NotSupportedException">Material or path storage admission fails before publication.</exception>
    internal void Add(Gr2Address address, Gr2MaterialTextureSelection result, int newPathEntries)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Texture is null || result.PolicyId != Gr2MaterialTextureSelection.GenericPolicy)
            throw new ArgumentException("Only positive generic material texture selections may be cached.", nameof(result));
        Admit(1, newPathEntries);
        _results.Add(address, result);
        _storedPathEntries += newPathEntries;
    }
}
