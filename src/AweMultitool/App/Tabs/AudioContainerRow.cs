using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.WinUI.Browsing;

namespace AweMultitool;

/// <summary>Adapts one indexed sound bank to shared grouped presentation without owning playback.</summary>
internal sealed class AudioContainerRow : IDisposable
{
    private AudioEntryRow[] _recovered = [];

    /// <summary>Creates live tiles once and borrows their references through the shared filter controller.</summary>
    /// <param name="source">The current catalog's exact bank or loose-file group.</param>
    /// <param name="catalog">The window's current display catalog.</param>
    internal AudioContainerRow(AudioSource source, IStringCatalog catalog)
    {
        Source = source;
        LiveItems = source.Live.Select(reference => new AudioEntryRow(reference, catalog)).ToArray();
        Filter = new BrowserFilterController<AudioEntryRow>(item => item.SearchFields);
        Filter.ReplaceItems(LiveItems);
        Presentation = new ThumbnailGroup(Filter.VisibleItems)
        {
            DisplayName = source.DisplayName,
            CanExpand = LiveItems.Length > 0 || !source.IsLooseFiles
        };
        RefreshMetadata(catalog);
    }

    /// <summary>The application-owned decoder/catalog identity; display names are not identities.</summary>
    internal AudioSource Source { get; }
    /// <summary>One retained tile for each indexed occurrence, in the original catalog order.</summary>
    internal AudioEntryRow[] LiveItems { get; }
    /// <summary>The shared metadata-only projection supplying both native layouts.</summary>
    internal BrowserFilterController<AudioEntryRow> Filter { get; }
    /// <summary>The same native group header for the source generation.</summary>
    internal ThumbnailGroup Presentation { get; }
    /// <summary>Whether explicit recovery has completed for the current option revision.</summary>
    internal bool RecoveryLoaded { get; private set; }
    /// <summary>Whether this group has a tracked recovery operation still draining.</summary>
    internal bool IsRecovering { get; set; }
    /// <summary>Invalidates publication after expansion or recovery-option changes.</summary>
    internal long Revision { get; set; }
    /// <summary>Borrowed cancellation handle; only the owning recovery operation disposes it.</summary>
    internal CancellationTokenSource? RecoveryCancellation { get; set; }

    /// <summary>Enumerates retained live then recovered tiles without allocating another source array.</summary>
    internal IEnumerable<AudioEntryRow> Items => LiveItems.Concat(_recovered);

    /// <summary>Publishes newly recovered occurrences after the caller verifies source and option revisions.</summary>
    /// <param name="references">Only nonduplicate, nonsilent recovered occurrences, in recovery order.</param>
    /// <param name="catalog">The current display catalog at publication time.</param>
    internal void SetRecovered(IReadOnlyList<AudioRef> references, IStringCatalog catalog)
    {
        foreach (var item in _recovered) item.ClearExportCheck();
        _recovered = references.Select(reference => new AudioEntryRow(reference, catalog)).ToArray();
        RecoveryLoaded = true;
        Filter.ReplaceItems(Items);
        RefreshMetadata(catalog);
    }

    /// <summary>Retires a recovery option's result while keeping live tiles and the current preview independent.</summary>
    /// <param name="catalog">The current display catalog.</param>
    internal void ResetRecovery(IStringCatalog catalog)
    {
        Revision++;
        RecoveryCancellation?.Cancel();
        Presentation.IsExpanded = false;
        foreach (var item in _recovered) item.ClearExportCheck();
        _recovered = [];
        RecoveryLoaded = false;
        Filter.ReplaceItems(LiveItems);
        RefreshMetadata(catalog);
    }

    /// <summary>Updates existing header and tile text without changing filtering, artwork or source ownership.</summary>
    /// <param name="catalog">The window's new display catalog.</param>
    internal void RefreshMetadata(IStringCatalog catalog)
    {
        foreach (var item in Items) item.SetDisplayCatalog(catalog);
        Presentation.Summary = LiveItems.Length == 0 && !Source.IsLooseFiles && !RecoveryLoaded
            ? catalog.GetString("AudioBrowser.RecoveryCandidate")
            : catalog.Format("AudioBrowser.GroupCount", LiveItems.Length, _recovered.Length);
        Presentation.Metadata = string.Join(Environment.NewLine,
            Source.DisplayName, Source.Path, Presentation.Summary);
    }

    /// <summary>Retires check callbacks, cancels pending recovery and releases filtering; tracked work retains its lease.</summary>
    public void Dispose()
    {
        Revision++;
        Presentation.ClearExportCheck();
        Presentation.CanCheck = false;
        RecoveryCancellation?.Cancel();
        foreach (var item in Items) item.ClearExportCheck();
        Filter.Dispose();
    }
}
