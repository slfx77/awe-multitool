using System.Globalization;
using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Adapts indexed and recovered sound occurrences to Shared's recursive export checks.</summary>
/// <remarks>
/// Use on the owning presentation thread. This adapter owns no source or playback resources. Discovery
/// changes registered handles; bank rules and exact exclusions remain in <see cref="AssetSelection"/>.
/// Mutations rebuild the immutable checked snapshot in O(N log N) time and O(N) temporary space for N
/// registered occurrences. Repeated count and capture reads do not scan the catalog.
/// </remarks>
internal sealed class AudioCheckSelection
{
    private readonly AssetSelection _selection;
    private readonly AssetReferenceComparer _identityComparer;
    private readonly Dictionary<string, string> _sourcePaths;
    private readonly Dictionary<AudioSource, string> _paths = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AudioSource, AudioRef[]> _live = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AudioSource, Dictionary<AudioRef, AssetReference>> _references =
        new(ReferenceEqualityComparer.Instance);
    private IReadOnlyList<AudioRef> _selected = Array.Empty<AudioRef>();

    /// <summary>Captures one source generation's bank and live-leaf handles without reading sound payloads.</summary>
    /// <param name="snapshot">The existing window source; the caller retains its lifetime.</param>
    /// <param name="sources">Banks and their live occurrences, copied before later discovery can change them.</param>
    /// <exception cref="ArgumentException">A bank handle repeats or a leaf belongs to a different bank.</exception>
    /// <exception cref="OperationCanceledException">The source generation has already retired.</exception>
    internal AudioCheckSelection(BrowserSnapshot snapshot, IReadOnlyList<AudioSource> sources)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(sources);
        Snapshot = snapshot;
        EnsureCurrent();
        _selection = new AssetSelection(snapshot.Source.Id, snapshot.Source.PathComparer);
        _identityComparer = new AssetReferenceComparer(snapshot.Source.PathComparer);
        _sourcePaths = new Dictionary<string, string>(snapshot.Source.PathComparer);
        var bankPaths = new Dictionary<string, string>(snapshot.Source.PathComparer);
        foreach (var source in sources)
        {
            ArgumentNullException.ThrowIfNull(source);
            var bankIdentity = source.IsLooseFiles ? "loose:" : "bank:" + source.Path;
            if (!bankPaths.TryGetValue(bankIdentity, out var path))
            {
                path = string.Create(CultureInfo.InvariantCulture, $"banks/{bankPaths.Count:D8}");
                bankPaths.Add(bankIdentity, path);
            }
            if (!_paths.TryAdd(source, path))
                throw new ArgumentException("An audio bank handle cannot be registered twice.", nameof(sources));
            var live = source.Live.ToArray();
            _live.Add(source, live);
            _references.Add(source, Register(source, live, Array.Empty<AudioRef>()));
        }
        EnsureCurrent();
    }

    /// <summary>The borrowed source generation; this adapter never acquires or retires a lease.</summary>
    internal BrowserSnapshot Snapshot { get; }

    /// <summary>The deduplicated checked count, including registered rows hidden by presentation filters.</summary>
    internal int SelectedCount => _selected.Count;

    /// <summary>Replaces recovered handles while retaining bank rules and exclusions for later rediscovery.</summary>
    /// <param name="source">An exact bank object supplied at construction.</param>
    /// <param name="recovered">The new complete recovered catalog; an empty collection retires previous handles.</param>
    /// <exception cref="ArgumentException">The bank is foreign or a recovered leaf belongs to another bank.</exception>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal void SetRecovered(AudioSource source, IReadOnlyList<AudioRef> recovered)
    {
        EnsureCurrent();
        ArgumentNullException.ThrowIfNull(recovered);
        _ = BankPath(source);
        var replacement = Register(source, _live[source], recovered);
        EnsureCurrent();
        _references[source] = replacement;
        RefreshSelected();
    }

    /// <summary>Tests membership by object handle, rejecting old discovery results even when their fields match.</summary>
    /// <param name="source">The bank handle to test.</param>
    /// <param name="reference">The exact current leaf handle to test.</param>
    /// <returns>Whether both handles remain registered in an unretired source generation.</returns>
    internal bool Contains(AudioSource source, AudioRef reference) =>
        !Snapshot.CancellationToken.IsCancellationRequested && source is not null && reference is not null &&
        _references.TryGetValue(source, out var references) && references.ContainsKey(reference);

    /// <summary>Reads a current leaf's recursive rule or exact override without changing preview focus.</summary>
    /// <param name="source">The registered bank handle.</param>
    /// <param name="reference">The registered sound handle.</param>
    /// <returns>Whether this exact source occurrence is checked.</returns>
    /// <exception cref="ArgumentException">Either handle is foreign or the recovered leaf has retired.</exception>
    internal bool IsChecked(AudioSource source, AudioRef reference) => _selection.IsSelected(Identity(source, reference));

    /// <summary>Aggregates currently registered leaves; an empty bank exposes its rule for future discoveries.</summary>
    /// <param name="source">The registered bank handle.</param>
    /// <returns>True for all checked, false for all unchecked, or null for a mixed bank.</returns>
    /// <exception cref="ArgumentException">The bank is not an exact registered handle.</exception>
    internal bool? GetState(AudioSource source)
    {
        var path = BankPath(source);
        bool? state = null;
        foreach (var identity in _references[source].Values)
        {
            var current = _selection.IsSelected(identity);
            if (state is { } previous && previous != current) return null;
            state = current;
        }
        return state ?? _selection.IsSelected(path);
    }

    /// <summary>Checks a whole bank, replacing descendant overrides and covering later recovered occurrences.</summary>
    /// <param name="source">The exact registered bank handle.</param>
    /// <param name="isChecked">The new recursive inclusion rule.</param>
    /// <exception cref="ArgumentException">The bank is not registered.</exception>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal void SetChecked(AudioSource source, bool isChecked)
    {
        EnsureCurrent();
        _selection.SetSelected(BankPath(source), isChecked);
        RefreshSelected();
    }

    /// <summary>Overrides one occurrence independently of its bank, name, visible row and preview focus.</summary>
    /// <param name="source">The exact registered bank handle.</param>
    /// <param name="reference">The exact registered live or recovered handle.</param>
    /// <param name="isChecked">The new occurrence inclusion rule.</param>
    /// <exception cref="ArgumentException">A handle is foreign or retired.</exception>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal void SetChecked(AudioSource source, AudioRef reference, bool isChecked)
    {
        EnsureCurrent();
        _selection.SetSelected(Identity(source, reference), isChecked);
        RefreshSelected();
    }

    /// <summary>Changes a captured group of leaves after validating every handle, rebuilding the checked snapshot once.</summary>
    /// <param name="items">Exact bank and leaf handles, such as the current visible projection.</param>
    /// <param name="isChecked">The inclusion rule applied only to those occurrences.</param>
    /// <exception cref="ArgumentException">Any bank or leaf is foreign or no longer registered; no checks change.</exception>
    /// <exception cref="OperationCanceledException">The source generation has retired; no checks change before validation ends.</exception>
    internal void SetChecked(IEnumerable<(AudioSource Source, AudioRef Reference)> items, bool isChecked)
    {
        EnsureCurrent();
        ArgumentNullException.ThrowIfNull(items);
        var captured = items.ToArray();
        var identities = captured.Select(item => Identity(item.Source, item.Reference))
            .Distinct(_identityComparer).ToArray();
        EnsureCurrent();
        foreach (var identity in identities) _selection.SetSelected(identity, isChecked);
        if (identities.Length > 0) RefreshSelected();
    }

    /// <summary>Clears every bank rule and occurrence override, including temporarily undiscovered sounds.</summary>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal void Clear()
    {
        EnsureCurrent();
        _selection.SetSelected(string.Empty, false);
        _selected = Array.Empty<AudioRef>();
    }

    /// <summary>Captures checked registered occurrences once each, independently of later filters or discovery.</summary>
    /// <returns>An immutable selection snapshot; the export owner must separately retain source ownership.</returns>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal IReadOnlyList<AudioRef> CaptureSelected()
    {
        EnsureCurrent();
        return _selected;
    }

    /// <summary>Builds replacement membership completely before publishing any discovery change.</summary>
    /// <param name="source">The bank whose immutable grouping path is already registered.</param>
    /// <param name="live">The original captured live handles.</param>
    /// <param name="recovered">New recovered handles; none are retained from an earlier discovery.</param>
    /// <returns>A reference-keyed mapping into Shared's exact occurrence identities.</returns>
    private Dictionary<AudioRef, AssetReference> Register(AudioSource source,
        IReadOnlyList<AudioRef> live, IReadOnlyList<AudioRef> recovered)
    {
        var registered = new Dictionary<AudioRef, AssetReference>(ReferenceEqualityComparer.Instance);
        foreach (var reference in live) AddReference(source, reference, false, registered);
        foreach (var reference in recovered) AddReference(source, reference, true, registered);
        return registered;
    }

    /// <summary>Validates bank provenance and registers a source extent without incorporating its display label.</summary>
    /// <param name="source">The expected bank or loose-file group.</param>
    /// <param name="reference">The exact source occurrence.</param>
    /// <param name="recovered">Whether the handle is being published by recovery.</param>
    /// <param name="registered">The unpublished replacement membership.</param>
    private void AddReference(AudioSource source, AudioRef reference, bool recovered,
        Dictionary<AudioRef, AssetReference> registered)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if ((reference.Origin == AudioOrigin.Recovered) != recovered ||
            source.IsLooseFiles != (reference.Origin == AudioOrigin.LooseFile) ||
            !source.IsLooseFiles && !Snapshot.Source.PathComparer.Equals(source.Path, reference.SourcePath))
            throw new ArgumentException("The sound occurrence does not belong to the registered audio bank.", nameof(reference));

        if (!_sourcePaths.TryGetValue(reference.SourcePath, out var sourcePath))
        {
            sourcePath = reference.SourcePath;
            _sourcePaths.Add(sourcePath, sourcePath);
        }
        // Retain first spelling under source equality; the length prefix keeps delimiters unambiguous.
        var occurrence = string.Create(CultureInfo.InvariantCulture,
            $"{sourcePath.Length}:{sourcePath}|{(int)reference.Origin}|{reference.Offset}|{reference.Length}|{reference.ChunkId}");
        registered.TryAdd(reference, new AssetReference(Snapshot.Source.Id, _paths[source] + "/sound", occurrence));
    }

    /// <summary>Resolves a registered bank without accepting a record-equal replacement handle.</summary>
    /// <param name="source">The handle supplied by presentation.</param>
    /// <returns>The immutable synthetic path used only for Shared recursive selection.</returns>
    private string BankPath(AudioSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return _paths.TryGetValue(source, out var path) ? path :
            throw new ArgumentException("The audio bank is not registered in this catalog.", nameof(source));
    }

    /// <summary>Resolves a registered leaf without accepting stale or merely record-equal handles.</summary>
    /// <param name="source">The exact registered bank.</param>
    /// <param name="reference">The exact live or current recovered sound.</param>
    /// <returns>The stable source occurrence used by Shared rules.</returns>
    private AssetReference Identity(AudioSource source, AudioRef reference)
    {
        _ = BankPath(source);
        ArgumentNullException.ThrowIfNull(reference);
        return _references[source].TryGetValue(reference, out var identity) ? identity :
            throw new ArgumentException("The sound is not registered in the current audio catalog.", nameof(reference));
    }

    /// <summary>Uses Shared's deterministic resolution and deduplication to publish one immutable capture.</summary>
    private void RefreshSelected()
    {
        var originals = new Dictionary<AssetReference, AudioRef>(_identityComparer);
        foreach (var references in _references.Values)
            foreach (var pair in references) originals.TryAdd(pair.Value, pair.Key);
        var resolved = _selection.Resolve(originals.Keys.Select(identity => new AssetEntry(identity, null, "audio")));
        _selected = Array.AsReadOnly(resolved.Select(entry => originals[entry.Reference]).ToArray());
    }

    /// <summary>Prevents retired source generations from admitting check changes or new exports.</summary>
    private void EnsureCurrent() => Snapshot.CancellationToken.ThrowIfCancellationRequested();
}
