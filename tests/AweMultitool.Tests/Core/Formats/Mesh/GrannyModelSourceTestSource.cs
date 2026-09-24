// SPDX-License-Identifier: 0BSD
using System.Runtime.CompilerServices;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>An exact-occurrence virtual catalog that records payload opens without granting physical-file authority.</summary>
internal sealed class GrannyModelSourceTestSource : IAssetSource
{
    private readonly Dictionary<AssetReference, (AssetEntry Entry, byte[] Bytes)> _entries = [];
    public string Id => "granny-reader-fixture";
    public string DisplayName => "Granny source fixtures";
    public StringComparer PathComparer => StringComparer.Ordinal;
    internal bool Disposed { get; private set; }
    internal List<AssetReference> Opened { get; } = [];
    internal List<string?> EnumeratedPrefixes { get; } = [];
    internal int EnumeratedEntries { get; private set; }

    /// <summary>Registers bytes under an original path and independently addressable archive occurrence.</summary>
    internal AssetEntry Add(string path, byte[] bytes, string? occurrence = null)
    {
        var entry = new AssetEntry(new AssetReference(Id, path, occurrence), bytes.Length);
        _entries.Add(entry.Reference, (entry, bytes));
        return entry;
    }

    /// <summary>Enumerates metadata without opening or copying any payload.</summary>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Disposed, this);
        EnumeratedPrefixes.Add(prefix);
        var directory = prefix is null ? string.Empty : AssetPath.Normalize(prefix).TrimEnd('/');
        foreach (var (entry, _) in _entries.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (directory.Length != 0 && !entry.Reference.Path.StartsWith(directory + "/", StringComparison.Ordinal)) continue;
            EnumeratedEntries++;
            yield return entry;
        }
    }

    /// <summary>Returns a newly owned stream for one exact occurrence, retaining source ownership with the caller.</summary>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Disposed, this);
        Opened.Add(reference);
        return ValueTask.FromResult<Stream>(new MemoryStream(_entries[reference].Bytes, writable: false));
    }

    /// <summary>Records source disposal independently of streams opened for reads.</summary>
    public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
}
