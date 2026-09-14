using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Supplies exact cabinet metadata and existing export checks to the shared native gallery.</summary>
/// <remarks>Payload decoding belongs to the source-leased shared thumbnail worker, independently of checks and focus.</remarks>
public sealed class ArchiveGalleryItem : ThumbnailItem<AssetReference>
{
    private readonly AssetCheckSelection<CabinetCatalogEntry> _selection;
    private readonly Func<BrowserSnapshot?> _currentSnapshot;
    private readonly bool _audio;
    private readonly bool _timedMedia;
    private IStringCatalog _catalog;

    /// <summary>Borrows one source's fixed check owner and an exact current-snapshot callback.</summary>
    /// <param name="entry">The original cabinet file-table object, including duplicate-path identity.</param>
    /// <param name="selection">The existing owner that contains this exact record.</param>
    /// <param name="currentSnapshot">The window's current valid selection source, or null when retired.</param>
    /// <param name="catalog">The window's display catalog; machine identities remain invariant.</param>
    /// <exception cref="ArgumentException">The record does not belong to the supplied selection.</exception>
    internal ArchiveGalleryItem(CabinetCatalogEntry entry, AssetCheckSelection<CabinetCatalogEntry> selection,
        Func<BrowserSnapshot?> currentSnapshot, IStringCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(currentSnapshot);
        ArgumentNullException.ThrowIfNull(catalog);
        if (!selection.ContainsNode(entry)) throw new ArgumentException("The archive record is not attached to this selection.", nameof(entry));
        Entry = entry;
        _selection = selection;
        _currentSnapshot = currentSnapshot;
        _catalog = catalog;
        var extension = Path.GetExtension(entry.OriginalPath).ToLowerInvariant();
        _audio = extension is ".wav" or ".wave" or ".ogg" or ".mp3" or ".flac" or ".aif" or ".aiff" or ".wma";
        _timedMedia = _audio || extension is ".vid" or ".mp4" or ".avi" or ".mpg" or ".mpeg" or ".wmv" or ".bik" or ".mov" or ".webm";
    }

    /// <summary>Gets the unchanged source record used for metadata, preview focus and original export.</summary>
    public CabinetCatalogEntry Entry { get; }

    /// <summary>Shows an explicitly unknown duration for named media, or the catalog byte count, without probing payloads.</summary>
    public override string Caption => _timedMedia ? _catalog.GetString("Archive.DurationUnknown") :
        _catalog.Format("Archive.ItemCaption", Entry.Length);

    /// <summary>Preserves the full original path, exact record identity and byte count in List mode.</summary>
    public override string ListCaption => _catalog.Format("Archive.ItemListCaption", Entry.OriginalPath, Entry.Reference.Path, Entry.Length);

    /// <summary>Marks safe export renaming without replacing the original record name.</summary>
    public override string Badge => Entry.HasConflictingPath ? _catalog.GetString("Archive.Renamed") : string.Empty;

    /// <summary>Admits bounded image candidates; the worker still identifies and validates their actual bytes.</summary>
    public override bool CanRequestThumbnail => CabinetImageThumbnailProducer.CanRequestThumbnail(Entry);

    /// <summary>Shows an audio or file marker until actual artwork is available; this does not claim format decoding.</summary>
    public override string NoArtworkGlyph => _audio ? "\uE8D6" : "\uE8A5";

    /// <summary>Allows checks only while the original fixed catalog still owns the current window source.</summary>
    public override bool CanCheck => ReferenceEquals(_currentSnapshot(), _selection.Snapshot);

    /// <summary>Forwards only export intent to the existing selection owner; preview focus is untouched.</summary>
    public override bool IsChecked
    {
        get => _selection.GetState(Entry) == true;
        set
        {
            // Native two-way bindings may echo a property refresh during the selection owner's notification.
            if (IsChecked == value) return;
            var snapshot = _currentSnapshot();
            if (snapshot is not null && ReferenceEquals(snapshot, _selection.Snapshot))
                _selection.SetChecked(snapshot, Entry, value);
            // Restore the authoritative value even after a delayed native callback was rejected.
            NotifyCheckStateChanged();
        }
    }

    /// <summary>Exposes all original list and detail fields through shared tooltips and accessibility bindings.</summary>
    public override string Metadata => _catalog.Format("Archive.Details", Entry.OriginalPath, Entry.Reference.Path,
        Entry.Volume, Entry.Offset, Entry.Length, Entry.StoredLength, Entry.ExportPath,
        Entry.HasConflictingPath ? _catalog.GetString("Archive.Collision") : string.Empty) +
        (_timedMedia ? Environment.NewLine + _catalog.GetString("Archive.DurationUnknown") : string.Empty) +
        (CanRequestThumbnail ? string.Empty : Environment.NewLine + _catalog.GetString("Archive.ArtworkUnavailable"));

    /// <summary>Updates an existing check binding after the source controller completes a coherent batch.</summary>
    public void RefreshChecks() => NotifyCheckStateChanged();

    /// <summary>Refreshes existing display-only bindings without opening a source or changing checks and focus.</summary>
    /// <param name="catalog">The newly selected display catalog.</param>
    public void SetDisplayCatalog(IStringCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        RefreshMetadata();
    }
}
