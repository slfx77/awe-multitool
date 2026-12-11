// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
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
            if (IsOmt(item)) _scopes.TryAdd(path, new Scope(path));
            for (var separator = path.LastIndexOf('/'); separator >= 0; separator = path.LastIndexOf('/'))
            {
                path = path[..separator];
                _scopes.TryAdd(path, new Scope(path));
            }
        }

        OuterItems = items.AsReadOnly();
        _checks = new AssetSelectionCatalog<Scope, Item>(snapshot, _scopes.Values, scope => scope.Path,
            scope => ReferenceEquals(scope, _root) ? MapItems(OuterItems) : []);
    }

    internal IReadOnlyList<Item> OuterItems { get; }
    internal int CheckedCount => _checks.SelectedCount;

    internal void SetChecked(Item item, bool value) => _checks.SetChecked(_root, item, value);
    internal bool IsChecked(Item item) => _checks.IsChecked(_root, item);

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
                _checks.ReplaceItems(_root, MapItems(OuterItems.Concat(discovered.Values.SelectMany(items => items))));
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
            items.Add(new Item(new AssetReference(_source.Id, path, occurrence), parent.CabinetEntry,
                child, omt.CatalogFingerprint));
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
        T result;
        if (item.Record is null)
        {
            await using var stream = await _source.OpenReadAsync(item.CabinetEntry.Reference, token).ConfigureAwait(false);
            result = await read(stream, token).ConfigureAwait(false);
        }
        else
        {
            await using var prepared = await ArchiveEntryMaterialization.CreateAsync(_source, item.CabinetEntry.Reference,
                token).ConfigureAwait(false);
            await using var omt = new OmtAssetSource(prepared.FilePath, token);
            await using var stream = await omt.OpenReadAsync(ResolveRecord(omt, item), token).ConfigureAwait(false);
            result = await read(stream, token).ConfigureAwait(false);
        }

        token.ThrowIfCancellationRequested();
        return result;
    }

    internal async Task<IReadOnlyList<OriginalAssetExportResult>> ExportAsync(bool expandContainers, string destination,
        CancellationToken cancellationToken)
    {
        await using var lease = _snapshot.AcquireLease();
        var groups = _checks.CaptureSelected().GroupBy(item => item.CabinetEntry).Select(group =>
        {
            var whole = group.SingleOrDefault(item => item.Record is null);
            var hasRecursiveRule = whole is not null && IsOmt(whole) &&
                _checks.GetState(_scopes[whole.Reference.Path]) == true;
            return (group.Key, Whole: whole, Children: group.Where(item => item.Record is not null).ToArray(),
                HasRecursiveRule: hasRecursiveRule);
        }).ToArray();

        var results = new List<OriginalAssetExportResult>();
        // Group by native object identity. A whole-container selection only covers its own exact child occurrences.
        foreach (var group in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group.Whole is { } whole && (!expandContainers || !IsOmt(whole)))
            {
                results.Add(await ExportItemAsync(_source, whole.CabinetEntry.Reference, whole, destination,
                    cancellationToken).ConfigureAwait(false));
                continue;
            }

            await using var prepared = await ArchiveEntryMaterialization.CreateAsync(_source, group.Key.Reference,
                cancellationToken).ConfigureAwait(false);
            await using var omt = new OmtAssetSource(prepared.FilePath, cancellationToken);
            var records = group.Whole is { } container && !group.HasRecursiveRule
                ? ProjectDirectory(omt, container, cancellationToken)
                : group.Children;
            foreach (var item in records)
                results.Add(await ExportItemAsync(omt, ResolveRecord(omt, item), item, destination,
                    cancellationToken).ConfigureAwait(false));
        }

        return results.AsReadOnly();
    }

    private static AssetReference ResolveRecord(OmtAssetSource omt, Item item)
    {
        if (!StringComparer.Ordinal.Equals(omt.CatalogFingerprint, item.OmtFingerprint))
            throw new IOException("The OMT directory changed after the cabinet child was discovered.");
        return new AssetReference(omt.Id, item.Record!.Reference.Path);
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
        ArchiveCatalogEntry? Record = null, string? OmtFingerprint = null);
}
