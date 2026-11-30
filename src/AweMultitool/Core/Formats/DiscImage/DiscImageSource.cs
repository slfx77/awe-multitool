using AweMultitool.Core.Formats.Archives;
using Slfx77.Multitool.Media.Discs;

namespace AweMultitool.Core.Formats.DiscImage;

/// <summary>Adapts a shared disc catalog to the existing AWE archive records and output naming policy.</summary>
/// <remarks>Entry streams borrow the shared owner and must finish before this adapter is disposed.</remarks>
internal sealed class DiscImageSource : IDisposable
{
    private readonly Iso9660Image _image;
    private readonly Dictionary<ArchiveEntry, Iso9660Entry> _entries = new(ReferenceEqualityComparer.Instance);
    private bool _disposed;

    /// <summary>Accepts a parsed shared source and records an exact mapping for each application occurrence.</summary>
    /// <param name="image">The shared owner transferred by the opener after successful construction.</param>
    internal DiscImageSource(Iso9660Image image)
    {
        _image = image;
        var entries = new List<ArchiveEntry>(image.Entries.Count);
        foreach (var entry in image.Entries)
        {
            var adapted = new ArchiveEntry
            {
                Name = entry.Name,
                Directory = entry.Directory,
                Size = entry.Length,
                Offset = entry.Sector
            };
            entries.Add(adapted);
            _entries.Add(adapted, entry);
        }
        Entries = entries.AsReadOnly();
    }

    /// <summary>The authored directory order, with exact payload lengths and sector addresses.</summary>
    internal IReadOnlyList<ArchiveEntry> Entries { get; }

    /// <summary>Opens the exact shared occurrence without reopening or reparsing the image.</summary>
    /// <param name="entry">A record from this adapter's catalog.</param>
    /// <param name="cancellationToken">Cancellation retained through every payload read.</param>
    /// <returns>A caller-owned stream borrowing this source's handle.</returns>
    /// <exception cref="ObjectDisposedException">The surrounding extraction has released its source.</exception>
    /// <exception cref="ArgumentException">The record belongs to another source.</exception>
    internal Stream OpenEntry(ArchiveEntry entry, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();
        if (!_entries.TryGetValue(entry, out var shared))
            throw new ArgumentException("The entry does not belong to this disc source.", nameof(entry));
        return _image.OpenEntry(shared, cancellationToken);
    }

    /// <summary>Closes the shared image after all borrowed payload streams have finished.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _image.Dispose();
    }
}
