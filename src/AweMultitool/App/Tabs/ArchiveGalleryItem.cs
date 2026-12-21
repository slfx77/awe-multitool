using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Supplies exact archive or loose-file metadata and existing export checks to the shared native gallery.</summary>
/// <remarks>Payload decoding belongs to the source-leased shared thumbnail worker, independently of checks and focus.</remarks>
public sealed class ArchiveGalleryItem : ThumbnailItem<AssetReference>
{
    private readonly AssetCheckSelection<object>? _selection;
    private readonly CabinetOmtCatalog? _cabinet;
    private readonly Action? _cabinetCheckChanged;
    private readonly Func<BrowserSnapshot?> _currentSnapshot;
    private readonly bool _audio;
    private readonly bool _timedMedia;
    private IStringCatalog _catalog;
    private MediaFileMetadata? _previewMetadata;

    /// <summary>Borrows one source's fixed check owner and an exact current-snapshot callback.</summary>
    /// <param name="entry">The original catalog object, including duplicate-path identity for archives.</param>
    /// <param name="selection">The existing owner that contains this exact record.</param>
    /// <param name="currentSnapshot">The window's current valid selection source, or null when retired.</param>
    /// <param name="catalog">The window's display catalog; machine identities remain invariant.</param>
    /// <exception cref="ArgumentException">The record does not belong to the supplied selection.</exception>
    internal ArchiveGalleryItem(ArchiveCatalogEntry entry, AssetCheckSelection<object> selection,
        Func<BrowserSnapshot?> currentSnapshot, IStringCatalog catalog) : this(entry, currentSnapshot, catalog)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (!selection.ContainsNode(entry)) throw new ArgumentException("The archive record is not attached to this selection.", nameof(entry));
        _selection = selection;
    }

    internal ArchiveGalleryItem(ArchiveCatalogEntry entry, CabinetOmtCatalog cabinet,
        Func<BrowserSnapshot?> currentSnapshot, IStringCatalog catalog, Action checkChanged)
        : this(entry, currentSnapshot, catalog)
    {
        if (!cabinet.Contains(entry)) throw new ArgumentException("The cabinet record is not attached to this selection.", nameof(entry));
        _cabinet = cabinet;
        _cabinetCheckChanged = checkChanged;
    }

    private ArchiveGalleryItem(ArchiveCatalogEntry entry, Func<BrowserSnapshot?> currentSnapshot, IStringCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(currentSnapshot);
        ArgumentNullException.ThrowIfNull(catalog);
        Entry = entry;
        _currentSnapshot = currentSnapshot;
        _catalog = catalog;
        KindId = ArchiveAssetTypeHints.GetKindId(entry);
        _audio = KindId == "Audio";
        _timedMedia = _audio || KindId == "Video";
        RefreshMetadata(catalog);
    }

    /// <summary>Gets the unchanged source record used for metadata, preview focus and original export.</summary>
    public ArchiveCatalogEntry Entry { get; }

    /// <summary>Gets the invariant filename-kind hint used only for visibility and generic presentation.</summary>
    public string KindId { get; }

    /// <summary>
    ///     Uses admitted metadata when available while keeping unknown timing distinct from a valid zero duration; other
    ///     files name their kind, as the designs' file cards do. The size stands at the end of the line.
    /// </summary>
    public override string Caption => KnownMedia is not null || _timedMedia ? DurationCaption :
        _catalog.GetString("ArchiveRecords.Kind." + KindId);

    /// <summary>The file's size at the end of the card's caption line; the list keeps the exact byte count.</summary>
    public override string Detail => SizeText.Format(Entry.Length, _catalog);

    /// <summary>The file's type in a box while the card has no picture, such as OMT or WAV.</summary>
    public override string TypeLabel => Path.GetExtension(Entry.OriginalPath).TrimStart('.').ToUpperInvariant();

    /// <summary>An archive shows as a container card, as the designs draw them.</summary>
    public override bool IsContainer => KindId == "Archive";

    /// <summary>Retains source identity and duration separately from the sortable byte count.</summary>
    public override string ListDetails => (Entry.IsLooseFile
        ? Entry.Reference.Path
        : _catalog.Format("Archive.Details.Path", Entry.OriginalPath, Entry.Reference.Path)) +
        (KnownMedia is not null || _timedMedia ? " · " + DurationCaption : string.Empty);

    /// <summary>Shows the original byte count even when a thumbnail rounds to a larger unit.</summary>
    public override string ListSize => _catalog.Format("Archive.Details.Bytes", Entry.Length);

    /// <summary>Preserves the full original path, exact record identity and byte count in List mode.</summary>
    public override string ListCaption => (Entry.IsLooseFile
        ? _catalog.Format("Files.ItemListCaption", Entry.Reference.Path, Entry.Length)
        : _catalog.Format("Archive.ItemListCaption", Entry.OriginalPath, Entry.Reference.Path, Entry.Length)) +
        (KnownMedia is not null || _timedMedia ? Environment.NewLine + DurationCaption : string.Empty);

    /// <summary>Marks safe export renaming without replacing the original record name.</summary>
    public override string Badge => Entry.HasConflictingPath ? _catalog.GetString("Archive.Renamed") : string.Empty;

    /// <summary>Admits bounded image, media and model candidates; the worker still validates their actual bytes.</summary>
    public override bool CanRequestThumbnail => ArchiveThumbnailProducer.CanRequestThumbnail(Entry);

    /// <summary>Keeps decoded image pixels centered at whole-pixel enlargement without altering file-backed model portraits.</summary>
    public override ThumbnailArtworkMode ArtworkMode => KindId is "Image" or "Texture"
        ? ThumbnailArtworkMode.PixelArt : ThumbnailArtworkMode.Default;

    /// <summary>Shows an audio or file marker until actual artwork is available; this does not claim format decoding.</summary>
    public override string NoArtworkGlyph
    {
        get
        {
            if (KnownMedia is { VideoTrackCount: > 0 }) return "\uE714";
            if (KindId == "Model") return "\uE7F4";
            return _audio || KnownMedia is { AudioTrackCount: > 0 } ? "\uE8D6" : "\uE8A5";
        }
    }

    /// <summary>Allows checks only while the original fixed catalog still owns the current window source.</summary>
    public override bool CanCheck => _currentSnapshot() is { } snapshot &&
        ReferenceEquals(snapshot, _cabinet?.Snapshot ?? _selection?.Snapshot);

    /// <summary>Forwards only export intent to the existing selection owner; preview focus is untouched.</summary>
    public override bool IsChecked
    {
        get => _cabinet?.IsChecked(Entry) ?? _selection?.GetState(Entry) == true;
        set
        {
            // Native two-way bindings may echo a property refresh during the selection owner's notification.
            if (IsChecked == value) return;
            var snapshot = _currentSnapshot();
            if (snapshot is not null && ReferenceEquals(snapshot, _cabinet?.Snapshot ?? _selection?.Snapshot))
            {
                if (_cabinet is { } cabinet)
                {
                    cabinet.SetChecked(Entry, value);
                    _cabinetCheckChanged?.Invoke();
                }
                else _selection?.SetChecked(snapshot, Entry, value);
            }
            // Restore the authoritative value even after a delayed native callback was rejected.
            NotifyCheckStateChanged();
        }
    }

    /// <summary>Exposes all original list and detail fields through shared tooltips and accessibility bindings.</summary>
    public override string Metadata
    {
        get
        {
            var collision = Entry.HasConflictingPath ? _catalog.GetString("Archive.Collision") : string.Empty;
            string text;
            if (Entry.IsLooseFile)
            {
                text = _catalog.Format("Files.Details", Entry.OriginalPath, Entry.Reference.Path,
                    Entry.Length, Entry.ExportPath);
                if (collision.Length > 0) text += Environment.NewLine + collision;
            }
            else if (Entry.OmtEntry is { } omt)
            {
                text = _catalog.Format("Archive.OmtDetails", Entry.OriginalPath, Entry.Reference.Path,
                    omt.Type, omt.Id, omt.TypeOrdinal, omt.IndexWithinType, Entry.Offset, Entry.Length, Entry.ExportPath);
                if (collision.Length > 0) text += Environment.NewLine + collision;
            }
            else if (Entry.DiscSector is { } sector)
            {
                text = _catalog.Format("Archive.DiscDetails", Entry.OriginalPath, Entry.Reference.Path,
                    sector, Entry.Length, Entry.ExportPath);
                if (collision.Length > 0) text += Environment.NewLine + collision;
            }
            else
            {
                text = _catalog.Format("Archive.Details", Entry.OriginalPath, Entry.Reference.Path,
                    Entry.Volume, Entry.Offset, Entry.Length, Entry.StoredLength, Entry.ExportPath, collision);
            }
            if (KnownMedia is not null || _timedMedia) text += Environment.NewLine + DurationCaption;
            if (KnownMedia is { } metadata)
            {
                text += Environment.NewLine + _catalog.Format("Archive.MediaTracks", metadata.AudioTrackCount, metadata.VideoTrackCount);
                if (metadata.VideoWidth is { } width && metadata.VideoHeight is { } height)
                    text += Environment.NewLine + _catalog.Format("Archive.MediaDimensions", width, height);
            }
            if (!CanRequestThumbnail) text += Environment.NewLine + _catalog.GetString(
                Entry.IsLooseFile ? "Files.ArtworkUnavailable" : "Archive.ArtworkUnavailable");
            return text;
        }
    }

    /// <summary>Uses the focused preview's result or the shared worker's generation-checked metadata without new source reads.</summary>
    private MediaFileMetadata? KnownMedia => _previewMetadata ?? MediaMetadata;

    /// <summary>Formats nonwrapping hours for display only; serialized identities and timing remain unchanged.</summary>
    private string DurationCaption
    {
        get
        {
            if (KnownMedia?.Duration is not { } duration) return _catalog.GetString("Archive.DurationUnknown");
            return duration.TotalHours >= 1
                ? string.Format(_catalog.Culture, "{0}:{1:00}:{2:00}", (long)duration.TotalHours, duration.Minutes, duration.Seconds)
                : string.Format(_catalog.Culture, "{0}:{1:00}", (long)duration.TotalMinutes, duration.Seconds);
        }
    }

    /// <summary>Publishes completed preview facts after the pane has checked the exact source and preview generations.</summary>
    /// <param name="metadata">The admitted metadata from the same immutable record bytes.</param>
    internal void SetPreviewMetadata(MediaFileMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        _previewMetadata = metadata;
        RefreshMetadata();
    }

    /// <summary>Updates an existing check binding after the source controller completes a coherent batch.</summary>
    public void RefreshChecks() => NotifyCheckStateChanged();

    /// <summary>Refreshes existing display-only bindings without opening a source or changing checks and focus.</summary>
    /// <param name="catalog">The newly selected display catalog.</param>
    public void SetDisplayCatalog(IStringCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        RefreshMetadata(catalog);
    }
}
