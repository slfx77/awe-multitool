// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Runtime.CompilerServices;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Archives;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Supplies synthetic archive records whose original keys deliberately differ from authored companion paths.</summary>
internal sealed class ArchiveModelTestSource : IArchiveAssetSource
{
    private readonly List<ArchiveCatalogEntry> _catalog = [];
    private readonly Dictionary<AssetReference, byte[]> _payloads = [];

    /// <summary>A unique owner identity prevents equal record numbers in separate archives from aliasing.</summary>
    public string Id { get; } = "archive-model-fixture:" + Guid.NewGuid().ToString("N");
    /// <summary>The synthetic source label; no physical archive is created.</summary>
    public string DisplayName => "Model companion archive";
    /// <summary>The descriptive path is never authority to reopen a payload.</summary>
    public string SourcePath => "synthetic-models.cab";
    /// <summary>A stable revision label for this fixture's immutable catalog during each read.</summary>
    public string CatalogFingerprint => "synthetic-model-catalog-v1";
    /// <summary>The fixture emulates an InstallShield catalog rather than its byte decoder.</summary>
    public ArchiveSourceKind Kind => ArchiveSourceKind.InstallShield;
    /// <summary>The declared cabinet family revision.</summary>
    public int FormatVersion => 7;
    /// <summary>Opaque original record keys have ordinal equality.</summary>
    public StringComparer PathComparer => StringComparer.Ordinal;
    /// <summary>Original records before any authored-path projection.</summary>
    public IReadOnlyList<ArchiveCatalogEntry> Catalog => _catalog;
    /// <summary>Exact original references consumed by all model and companion reads.</summary>
    internal List<AssetReference> Opened { get; } = [];
    /// <summary>Number of original streams still owned by an active caller.</summary>
    internal int ActiveStreams { get; private set; }
    /// <summary>Whether the actual source owner has retired admission.</summary>
    internal bool Disposed { get; private set; }
    /// <summary>Optional callback after opening a counted stream, used to cancel an admitted source read.</summary>
    internal Action<AssetReference>? OnOpened { get; set; }
    /// <summary>Optionally wraps the original opened cursor; the returned stream owns that cursor and must preserve its identity.</summary>
    internal Func<AssetReference, Stream, Stream>? WrapRead { get; set; }
    /// <summary>Whether fixture cursors expose forward-only capability while retaining bounded payload bytes.</summary>
    internal bool ForwardOnly { get; set; }

    /// <summary>Adds original metadata without sanitizing the authored directory or filename.</summary>
    /// <param name="directory">Original directory, including deliberate unsafe-path cases.</param>
    /// <param name="name">Original leaf label, including duplicate names.</param>
    /// <param name="bytes">Fixture-owned payload consumed only after an exact record is opened.</param>
    /// <param name="declaredLength">Optional captured metadata length, independent of actual bytes for admission tests.</param>
    /// <returns>The occurrence retained by the real browser catalog.</returns>
    internal ArchiveCatalogEntry Add(string directory, string name, byte[] bytes, long? declaredLength = null)
    {
        var ordinal = _catalog.Count;
        var reference = new AssetReference(Id, "records/" + ordinal.ToString("D8", CultureInfo.InvariantCulture));
        var descriptor = new ArchiveEntry { Directory = directory, Name = name, Size = declaredLength ?? bytes.Length };
        var entry = new ArchiveCatalogEntry(ordinal, reference, descriptor,
            "export/" + ordinal.ToString(CultureInfo.InvariantCulture) + ".bin", false);
        _catalog.Add(entry);
        _payloads.Add(reference, bytes);
        return entry;
    }

    /// <summary>Resolves exact opaque record keys, never authored paths or export names.</summary>
    public ArchiveCatalogEntry GetEntry(AssetReference reference)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        return _catalog.SingleOrDefault(entry => entry.Reference == reference)
            ?? throw new ArgumentException("Unknown original archive record.", nameof(reference));
    }

    /// <summary>Enumerates original metadata while leaving all payload streams unopened.</summary>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var entry in _catalog)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(Disposed, this);
            if (prefix is null || AssetPath.IsWithin(entry.Reference.Path, prefix, PathComparer))
                yield return new AssetEntry(entry.Reference, entry.Length);
        }
        await Task.CompletedTask;
    }

    /// <summary>Opens a counted borrowed payload whose disposal cannot retire the source.</summary>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GetEntry(reference);
        Opened.Add(reference);
        ActiveStreams++;
        var input = new ArchiveModelTestStream(_payloads[reference], () => ActiveStreams--, !ForwardOnly);
        OnOpened?.Invoke(reference);
        return ValueTask.FromResult(WrapRead?.Invoke(reference, input) ?? input);
    }

    /// <summary>Retires only future opens; existing streams remain independently owned.</summary>
    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}
