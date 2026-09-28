// SPDX-License-Identifier: 0BSD
using System.Runtime.CompilerServices;
using System.Text;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Provides exact virtual companion occurrences without retaining their potentially large trailing bytes.</summary>
internal sealed class AseTextureStreamingSource : IAssetSource, IDisposable
{
    private readonly Dictionary<AssetReference, (AssetEntry Entry, byte[] Prefix, long Length, bool Seekable)> _entries = [];

    /// <inheritdoc />
    public string Id => "ase-streaming-fixture";
    /// <inheritdoc />
    public string DisplayName => "Virtual streamed ASE companions";
    /// <inheritdoc />
    public StringComparer PathComparer => StringComparer.Ordinal;
    /// <summary>Whether the caller, rather than the adapter, retired this source.</summary>
    internal bool Disposed { get; private set; }
    /// <summary>Exact acquired occurrences and their independently observable cursor lifetimes.</summary>
    internal List<(AssetReference Reference, AseTextureStreamingStream Stream)> Opened { get; } = [];
    /// <summary>Optional cancellation injection after a positive read, with the cursor's cumulative read count.</summary>
    internal Action<AssetReference, long>? OnRead { get; set; }

    /// <summary>Registers a small real ASE source with honest metadata.</summary>
    internal AssetEntry AddText(string path, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return Add(path, bytes, bytes.Length, bytes.Length);
    }

    /// <summary>Registers a byte prefix followed by virtual 0xA5 padding; catalog size can be missing or incorrect.</summary>
    internal AssetEntry Add(string path, byte[] prefix, long length, long? declaredLength, bool seekable = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, prefix.LongLength);
        var entry = new AssetEntry(new AssetReference(Id, path), declaredLength);
        _entries.Add(entry.Reference, (entry, prefix, length, seekable));
        return entry;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        await Task.CompletedTask;
        foreach (var item in _entries.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (prefix is null || item.Entry.Reference.Path.StartsWith(prefix, StringComparison.Ordinal))
                yield return item.Entry;
        }
    }

    /// <inheritdoc />
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var item = _entries[reference];
        var stream = new AseTextureStreamingStream(item.Prefix, item.Length, item.Seekable,
            count => OnRead?.Invoke(reference, count));
        Opened.Add((reference, stream));
        return ValueTask.FromResult<Stream>(stream);
    }

    /// <inheritdoc />
    public void Dispose() { Disposed = true; GC.SuppressFinalize(this); }
    /// <inheritdoc />
    public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
}
