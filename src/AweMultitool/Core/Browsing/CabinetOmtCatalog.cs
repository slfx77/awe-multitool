// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Operations;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Browsing;

/// <summary>Projects compressed OMT members into the owning cabinet opening without changing native record keys.</summary>
/// <remarks>Selection and membership changes belong to the presentation thread. No decoded OMT is retained by the catalog.</remarks>
internal sealed class CabinetOmtCatalog
{
    private readonly BrowserSnapshot _snapshot;
    private readonly InstallShieldAssetSource _source;
    private readonly AssetSelectionCatalog<Scope, Item> _checks;
    private readonly Scope _root = new(string.Empty);
    private readonly Dictionary<string, Scope> _scopes = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _discovery = new(1, 1);
    private Dictionary<Item, IReadOnlyList<Item>> _children = new(ReferenceEqualityComparer.Instance);
    private Dictionary<AssetReference, Item> _publishedChildren = new();
    private readonly Dictionary<ArchiveCatalogEntry, Item> _cabinetItems = new(ReferenceEqualityComparer.Instance);
    private IReadOnlyList<ArchiveCatalogEntry> _entries;

    internal CabinetOmtCatalog(BrowserSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _snapshot = snapshot;
        _source = snapshot.Source as InstallShieldAssetSource
            ?? throw new ArgumentException("The browser opening is not an InstallShield cabinet.", nameof(snapshot));

        _scopes.Add(_root.Path, _root);
        var items = new List<Item>(_source.Catalog.Count);
        foreach (var entry in _source.Catalog)
        {
            var path = entry.ExportPath;
            var item = new Item(new AssetReference(_source.Id, path, entry.Reference.Path), entry);
            items.Add(item);
            _cabinetItems.Add(entry, item);
            if (IsOmt(item)) _scopes.TryAdd(path, new Scope(path));
            for (var separator = path.LastIndexOf('/'); separator >= 0; separator = path.LastIndexOf('/'))
            {
                path = path[..separator];
                _scopes.TryAdd(path, new Scope(path));
            }
        }

        OuterItems = items.AsReadOnly();
        _entries = _source.Catalog;
        _checks = new AssetSelectionCatalog<Scope, Item>(snapshot, _scopes.Values, scope => scope.Path,
            scope => ReferenceEquals(scope, _root) ? MapItems(OuterItems) : []);
    }

    internal IReadOnlyList<Item> OuterItems { get; }
    internal BrowserSnapshot Snapshot => _snapshot;
    internal IReadOnlyList<ArchiveCatalogEntry> Entries => Volatile.Read(ref _entries);
    internal int CheckedCount => _checks.SelectedCount;

    internal void SetChecked(Item item, bool value) => _checks.SetChecked(_root, item, value);
    internal bool IsChecked(Item item) => _checks.IsChecked(_root, item);
    internal bool Contains(ArchiveCatalogEntry entry) => TryResolve(entry) is not null;
    internal bool IsChecked(ArchiveCatalogEntry entry) => TryResolve(entry) is { } item && IsChecked(item);
    internal void SetChecked(ArchiveCatalogEntry entry, bool value)
    {
        if (TryResolve(entry) is { } item) SetChecked(item, value);
    }

    internal void CheckVisible(IEnumerable<ArchiveCatalogEntry> entries) => _checks.SetChecked(
        entries.Select(entry => (_root, TryResolve(entry) ?? throw new ArgumentException("The entry has retired."))), true);

    internal void Clear() => _checks.Clear();
    internal IReadOnlyList<AssetReference> CaptureChecked() => _checks.CaptureSelected()
        .Select(item => item.BrowserEntry.Reference).ToArray();

    private Item? TryResolve(ArchiveCatalogEntry entry)
    {
        if (_snapshot.CancellationToken.IsCancellationRequested) return null;
        if (_cabinetItems.TryGetValue(entry, out var outer)) return outer;
        return Volatile.Read(ref _publishedChildren).TryGetValue(entry.Reference, out var child) &&
            ReferenceEquals(entry, child.BrowserEntry) ? child : null;
    }

    internal bool CanOpenContainer(ArchiveCatalogEntry entry) => _cabinetItems.TryGetValue(entry, out var item) && IsOmt(item);

    internal async Task<IReadOnlyList<ArchiveCatalogEntry>> OpenContainerAsync(ArchiveCatalogEntry entry,
        CancellationToken token)
    {
        var items = await OpenContainerAsync(_cabinetItems[entry], token);
        return items.Select(item => item.BrowserEntry).ToArray();
    }

    internal ArchiveCatalogEntry GetEntry(AssetReference reference) =>
        Volatile.Read(ref _publishedChildren).TryGetValue(reference, out var child)
            ? child.BrowserEntry : _source.GetEntry(reference);

    internal async ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken token)
    {
        if (!Volatile.Read(ref _publishedChildren).TryGetValue(reference, out var child))
            return await _source.OpenReadAsync(reference, token).ConfigureAwait(false);

        var record = child.Record!;
        if (!record.CanRead) throw new NotSupportedException("The OMT entry exceeds the read limit or has an invalid range.");
        await using var input = await _source.OpenReadAsync(child.CabinetEntry.Reference, token).ConfigureAwait(false);
        return await Task.Run(() => OpenChildRange(input, child, record, token), token).ConfigureAwait(false);
    }

    private static Stream OpenChildRange(Stream input, Item child, ArchiveCatalogEntry record, CancellationToken token)
    {
        var prepared = SeekableInputSnapshot.Create(input, child.CabinetEntry.Length, token);
        try
        {
            var directory = OmtFile.ReadStrict(prepared.Stream, token);
            var fingerprint = OmtAssetSource.Fingerprint(prepared.Stream, directory, token);
            VerifyFingerprint(fingerprint, child);
            return new OwnedReadStream(prepared.OpenRead(record.Offset, record.Length, token), prepared);
        }
        catch
        {
            prepared.Dispose();
            throw;
        }
    }

    internal async Task<IReadOnlyList<Item>> OpenContainerAsync(Item item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Record is not null || !IsOmt(item) || !_checks.Contains(_root, item))
            throw new ArgumentException("The item is not an OMT file in this cabinet opening.", nameof(item));

        var scope = _scopes[item.Reference.Path];
        var children = await DiscoverAsync(scope, [item], checkContents: false, cancellationToken);
        return children[item];
    }

    internal async Task SelectContentsAsync(string path, CancellationToken cancellationToken)
    {
        var scope = _scopes[AssetPath.Normalize(path)];
        var candidates = OuterItems.Where(item => IsOmt(item) &&
            AssetPath.IsWithin(item.Reference.Path, scope.Path, _source.PathComparer));
        await DiscoverAsync(scope, candidates, checkContents: true, cancellationToken);
    }

    private async Task<Dictionary<Item, IReadOnlyList<Item>>> DiscoverAsync(Scope scope, IEnumerable<Item> candidates,
        bool checkContents, CancellationToken cancellationToken)
    {
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _snapshot.CancellationToken);
        var token = operation.Token;
        await _discovery.WaitAsync(token);
        try
        {
            await using var lease = _snapshot.AcquireLease();
            var discovered = new Dictionary<Item, IReadOnlyList<Item>>(_children, ReferenceEqualityComparer.Instance);
            foreach (var item in candidates)
            {
                token.ThrowIfCancellationRequested();
                if (!discovered.ContainsKey(item)) discovered.Add(item, await ReadDirectoryAsync(item, token));
            }

            token.ThrowIfCancellationRequested();
            // One membership group avoids a partially committed series of ReplaceItems calls. Command scopes retain rules only.
            if (discovered.Count != _children.Count)
            {
                var members = discovered.Values.SelectMany(items => items).ToArray();
                _checks.ReplaceItems(_root, MapItems(OuterItems.Concat(members)));
                Volatile.Write(ref _publishedChildren, members.ToDictionary(item => item.Reference));
                Volatile.Write(ref _entries, Array.AsReadOnly(_source.Catalog.Concat(members.Select(item => item.BrowserEntry)).ToArray()));
            }
            if (checkContents) _checks.SetChecked(scope, true);
            _children = discovered;
            return discovered;
        }
        finally
        {
            _discovery.Release();
        }
    }

    private async Task<IReadOnlyList<Item>> ReadDirectoryAsync(Item parent, CancellationToken token)
    {
        await using var prepared = await ArchiveEntryMaterialization.CreateAsync(_source, parent.CabinetEntry.Reference,
            token).ConfigureAwait(false);
        await using var omt = new OmtAssetSource(prepared.FilePath, token);
        return ProjectDirectory(omt, parent, token);
    }

    private IReadOnlyList<Item> ProjectDirectory(OmtAssetSource omt, Item parent, CancellationToken token)
    {
        var items = new List<Item>(omt.Catalog.Count);
        foreach (var child in omt.Catalog)
        {
            token.ThrowIfCancellationRequested();
            var path = parent.Reference.Path + "/" + child.ExportPath;
            var occurrence = parent.CabinetEntry.Reference.Path + "!" + child.Reference.Path;
            var reference = new AssetReference(_source.Id, path, occurrence);
            var projected = new ArchiveCatalogEntry(child.Index, reference, child.Descriptor, path,
                child.HasConflictingPath, child.OmtEntry);
            items.Add(new Item(reference, parent.CabinetEntry, child, omt.CatalogFingerprint) { BrowserEntry = projected });
        }

        return items.AsReadOnly();
    }

    internal async Task<T> ReadPreviewAsync<T>(Item item, Func<Stream, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken)
    {
        if (!_checks.Contains(_root, item)) throw new ArgumentException("The item has retired.", nameof(item));
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _snapshot.CancellationToken);
        var token = operation.Token;
        await using var lease = _snapshot.AcquireLease();
        await using var stream = await OpenReadAsync(item.BrowserEntry.Reference, token).ConfigureAwait(false);
        var result = await read(stream, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return result;
    }

    internal async Task<IReadOnlyList<OriginalAssetExportResult>> ExportAsync(bool expandContainers, string destination,
        CancellationToken cancellationToken)
    {
        await using var lease = _snapshot.AcquireLease();
        var export = CaptureExport(expandContainers);
        return await export(destination, cancellationToken).ConfigureAwait(false);
    }

    internal Func<string, CancellationToken, Task<IReadOnlyList<OriginalAssetExportResult>>> CaptureExport(
        bool expandContainers, Action<Exception>? recordFailure = null)
    {
        var groups = _checks.CaptureSelected().GroupBy(item => item.CabinetEntry).Select(group =>
        {
            var whole = group.SingleOrDefault(item => item.Record is null);
            var hasRecursiveRule = whole is not null && IsOmt(whole) &&
                _checks.GetState(_scopes[whole.Reference.Path]) == true;
            return (group.Key, Whole: whole, Children: group.Where(item => item.Record is not null).ToArray(),
                HasRecursiveRule: hasRecursiveRule);
        }).ToArray();

        return (destination, token) => ExportCapturedAsync(expandContainers, groups, destination, recordFailure, token);
    }

    /// <summary>Captures just the focused occurrence without changing the existing batch selection.</summary>
    internal Func<string, CancellationToken, Task<IReadOnlyList<OriginalAssetExportResult>>> CaptureFocusedExport(
        ArchiveCatalogEntry entry, Action<Exception>? recordFailure = null)
    {
        var item = TryResolve(entry) ?? throw new ArgumentException("The entry has retired.", nameof(entry));
        var group = (item.CabinetEntry, Whole: item.Record is null ? item : null,
            Children: item.Record is not null ? new[] { item } : Array.Empty<Item>(), HasRecursiveRule: false);
        return (destination, token) => ExportCapturedAsync(false, [group], destination, recordFailure, token);
    }

    private async Task<IReadOnlyList<OriginalAssetExportResult>> ExportCapturedAsync(bool expandContainers,
        IReadOnlyList<(ArchiveCatalogEntry Key, Item? Whole, Item[] Children, bool HasRecursiveRule)> groups,
        string destination, Action<Exception>? recordFailure, CancellationToken cancellationToken)
    {
        var results = new List<OriginalAssetExportResult>();
        // Group by native object identity. A whole-container selection only covers its own exact child occurrences.
        foreach (var group in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (group.Whole is { } whole && (!expandContainers || !IsOmt(whole)))
                {
                    await WriteAsync(_source, whole.CabinetEntry.Reference, whole).ConfigureAwait(false);
                    continue;
                }

                await using var prepared = await ArchiveEntryMaterialization.CreateAsync(_source, group.Key.Reference,
                    cancellationToken).ConfigureAwait(false);
                await using var omt = new OmtAssetSource(prepared.FilePath, cancellationToken);
                var records = group.Whole is { } container && !group.HasRecursiveRule
                    ? ProjectDirectory(omt, container, cancellationToken)
                    : group.Children;
                foreach (var item in records) await WriteAsync(omt, ResolveRecord(omt, item), item).ConfigureAwait(false);
            }
            catch (Exception error) when (recordFailure is not null && ArchiveExportItemOperation.IsRecoverable(error))
            {
                recordFailure(error);
            }
        }

        return results.AsReadOnly();

        async Task WriteAsync(IArchiveAssetSource source, AssetReference original, Item item)
        {
            try
            {
                results.Add(await ExportItemAsync(source, original, item, destination, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception error) when (recordFailure is not null && ArchiveExportItemOperation.IsRecoverable(error))
            {
                recordFailure(error);
            }
        }
    }

    private static AssetReference ResolveRecord(OmtAssetSource omt, Item item)
    {
        VerifyFingerprint(omt.CatalogFingerprint, item);
        return new AssetReference(omt.Id, item.Record!.Reference.Path);
    }

    private static void VerifyFingerprint(string fingerprint, Item item)
    {
        if (!StringComparer.Ordinal.Equals(fingerprint, item.OmtFingerprint))
            throw new IOException("The OMT directory changed after the cabinet child was discovered.");
    }

    private static async Task<OriginalAssetExportResult> ExportItemAsync(IArchiveAssetSource source, AssetReference original,
        Item item, string destination, CancellationToken token)
    {
        var result = await AweOperations.ExportOriginalAsync(
            new OriginalAssetExportRequest(source, original, (item.Record ?? item.CabinetEntry).Length,
                item.Reference.Path, destination), token).ConfigureAwait(false);
        return result with { Reference = item.Reference };
    }

    private static bool IsOmt(Item item) => item.CabinetEntry.OriginalPath.EndsWith(".omt", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<KeyValuePair<Item, AssetReference>> MapItems(IEnumerable<Item> items) =>
        items.Select(item => new KeyValuePair<Item, AssetReference>(item, item.Reference));

    private sealed record Scope(string Path);

    internal sealed record Item(AssetReference Reference, ArchiveCatalogEntry CabinetEntry,
        ArchiveCatalogEntry? Record = null, string? OmtFingerprint = null)
    {
        internal ArchiveCatalogEntry BrowserEntry { get; init; } = CabinetEntry;
    }
}
