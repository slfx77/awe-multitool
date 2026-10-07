using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Retains one scanned occurrence or source failure for native rows and metadata-only details.</summary>
public sealed class RecoveryAssetRow : ThumbnailItem<RecoveryAssetRow>
{
    private IStringCatalog _catalog;
    private readonly InspectionDomain _domain;
    private readonly string? _error;

    /// <summary>Adapts one exact candidate while borrowing the scan owner's open source handle.</summary>
    /// <param name="source">The retained source and its complete scan accounting.</param>
    /// <param name="asset">The candidate returned by that source's portable scan.</param>
    /// <param name="index">The immutable row occurrence within this run.</param>
    /// <param name="catalog">The window's current display catalog.</param>
    [SetsRequiredMembers]
    internal RecoveryAssetRow(CarveSourceResult source, CarvedAsset asset, int index, IStringCatalog catalog)
    {
        Source = source;
        Reference = this;
        Asset = asset;
        SourcePath = source.SourcePath;
        DisplayName = asset.SuggestedName + asset.Extension;
        AutomationId = "Recovery.Result." + index.ToString(CultureInfo.InvariantCulture);
        _catalog = catalog;
        _domain = new InspectionDomain(source, 0, asset, typeof(RecoveryAssetRow), this, 0);
        RefreshMetadata(catalog);
    }

    /// <summary>Retains a per-source error without manufacturing a recovered asset or opening a source.</summary>
    /// <param name="sourcePath">The exact failed source path.</param>
    /// <param name="error">The original diagnostic text.</param>
    /// <param name="index">The immutable row occurrence within this run.</param>
    /// <param name="catalog">The window's current display catalog.</param>
    [SetsRequiredMembers]
    internal RecoveryAssetRow(string sourcePath, string error, int index, IStringCatalog catalog)
    {
        SourcePath = sourcePath;
        Reference = this;
        _error = error;
        DisplayName = Path.GetFileName(sourcePath);
        AutomationId = "Recovery.Result." + index.ToString(CultureInfo.InvariantCulture);
        _catalog = catalog;
        _domain = new InspectionDomain(this, 0, this, typeof(RecoveryAssetRow), this, 0);
        RefreshMetadata(catalog);
    }

    /// <summary>The borrowed scan source, including the handle kept open until all exports drain.</summary>
    internal CarveSourceResult? Source { get; }
    /// <summary>The original portable candidate; null identifies a source error.</summary>
    internal CarvedAsset? Asset { get; }
    /// <summary>The borrowed scan identity used to reject retired artwork requests without creating another source owner.</summary>
    internal CarveScanResult? ThumbnailScan { get; init; }
    /// <summary>The invariant full source identity exposed by search and accessibility.</summary>
    public string SourcePath { get; }
    /// <summary>A stable native row identifier independent of localized display text.</summary>
    public string AutomationId { get; }
    /// <summary>Only recovered canvases and sounds request bounded background artwork.</summary>
    public override bool CanRequestThumbnail => Source is not null && Asset is { } asset &&
        (asset.Kind == CarvedKind.Wave || CarvedThumbnailProducer.CanRequestThumbnail(asset));
    /// <summary>Sounds use a music note when no embedded artwork exists; other kinds retain the shared file marker.</summary>
    public override string NoArtworkGlyph => Asset?.Kind == CarvedKind.Wave ? "\uE8D6" : base.NoArtworkGlyph;
    /// <summary>Sounds expose verified timing or explicit unknown timing; other tiles retain their original kind.</summary>
    public override string Caption
    {
        get
        {
            if (Asset?.Kind != CarvedKind.Wave) return KindText;
            return MediaMetadata?.Duration is { } duration
                ? FormatDuration(duration) : _catalog.GetString("AudioBrowser.DurationUnknown");
        }
    }
    /// <summary>Includes all original table fields in hover and assistive-technology text without truncation.</summary>
    public override string Metadata => string.Join(Environment.NewLine,
        DisplayName, MetadataSummary, Badge, Caption);
    /// <summary>The captured byte offset for numeric sorting; source failures have no asset offset.</summary>
    public int? Offset => Asset?.Offset;
    /// <summary>The captured payload length for numeric sorting; source failures have no payload length.</summary>
    public int? Length => Asset?.Length;
    /// <summary>The invariant source kind used for sorting independently of display language.</summary>
    public string KindSortKey => Asset?.Kind.ToString() ?? string.Empty;
    /// <summary>The invariant recovery provenance used for sorting independently of display language.</summary>
    public string OriginSortKey => Asset?.Origin.ToString() ?? string.Empty;
    /// <summary>Groups failures, unique, duplicate, silent and duplicate-silent rows without sorting translated labels.</summary>
    public int StatusSortKey => Asset switch
    {
        null => -1,
        { IsDuplicate: true, IsSilent: true } => 3,
        { IsDuplicate: true } => 1,
        { IsSilent: true } => 2,
        _ => 0
    };
    /// <summary>The localized asset kind, or an explicit absence for a failed source.</summary>
    public string KindText => _catalog.GetString(Asset is { } asset ? "Recovery.Kind." + asset.Kind : "Recovery.Table.NotApplicable");
    /// <summary>The original hexadecimal byte offset, or an explicit absence for a failed source.</summary>
    public string OffsetText => Asset is { } asset ? $"0x{asset.Offset:X8}" : _catalog.GetString("Recovery.Table.NotApplicable");
    /// <summary>The payload byte count in the current display language, or an explicit absence for a failed source.</summary>
    public string LengthText => Asset is { } asset ? _catalog.Format("Recovery.Bytes", asset.Length) : _catalog.GetString("Recovery.Table.NotApplicable");
    /// <summary>The localized scan provenance, or an explicit absence for a failed source.</summary>
    public string OriginText => _catalog.GetString(Asset is { } asset ? OriginKey(asset) : "Recovery.Table.NotApplicable");
    /// <summary>Readable metadata exposes kind, offset, byte length, provenance and the original source.</summary>
    public string MetadataSummary => Asset is not { } asset ? SourcePath + Environment.NewLine + _error :
        SourcePath + Environment.NewLine + _catalog.Format("Recovery.RowSummary",
            _catalog.GetString("Recovery.Kind." + asset.Kind), asset.Offset, asset.Length,
            _catalog.GetString(OriginKey(asset)));
    /// <summary>Reports duplicate and silence flags without implying that raw shape data can be previewed.</summary>
    public override string Badge => _catalog.GetString(Asset switch
    {
        null => "Recovery.Error",
        { IsDuplicate: true, IsSilent: true } => "Recovery.DuplicateSilent",
        { IsDuplicate: true } => "Recovery.Duplicate",
        { IsSilent: true } => "Recovery.Silent",
        _ => "Recovery.Unique"
    });
    /// <summary>The complete native accessible caption for this occurrence.</summary>
    public string AccessibleName => DisplayName + Environment.NewLine + MetadataSummary + Environment.NewLine + Badge;
    /// <summary>Invariant scan metadata supports shared search without reopening or decoding any file.</summary>
    internal IEnumerable<string?> SearchFields => [DisplayName, SourcePath, Asset?.Kind.ToString(),
        Asset?.Offset.ToString(CultureInfo.InvariantCulture), Asset is { } asset ? $"0x{asset.Offset:X8}" : null,
        Asset?.Length.ToString(CultureInfo.InvariantCulture), Asset?.Origin.ToString(), Asset?.Description,
        Asset?.IsDuplicate == true ? "duplicate" : null, Asset?.IsSilent == true ? "silent" : null, _error];

    /// <summary>Refreshes existing row properties without replacing selection or rescanning the source.</summary>
    /// <param name="catalog">The new window display catalog.</param>
    internal void SetDisplayCatalog(IStringCatalog catalog)
    {
        _catalog = catalog;
        RefreshMetadata(catalog);
        OnPropertyChanged(nameof(KindText));
        OnPropertyChanged(nameof(OffsetText));
        OnPropertyChanged(nameof(LengthText));
        OnPropertyChanged(nameof(OriginText));
        OnPropertyChanged(nameof(MetadataSummary));
        OnPropertyChanged(nameof(Badge));
        OnPropertyChanged(nameof(AccessibleName));
    }

    /// <summary>Builds copied structured facts whose resource expressions follow later language changes.</summary>
    /// <returns>A metadata document that owns no stream, reader or preview.</returns>
    internal StructuredDocument CreateDetails()
    {
        List<DocumentProperty> facts = [Fact("Recovery.SourcePath", DocumentText.Raw(SourcePath))];
        if (Asset is { } asset && Source is { } source)
        {
            facts.Add(Fact("Recovery.OutputName", DocumentText.Raw(DisplayName)));
            facts.Add(Fact("Recovery.Kind", DocumentText.Resource("Recovery.Kind." + asset.Kind)));
            facts.Add(Fact("Recovery.Offset", DocumentText.Raw($"0x{asset.Offset:X8}")));
            facts.Add(Fact("Recovery.Length", DocumentText.Resource("Recovery.Bytes", asset.Length)));
            facts.Add(Fact("Recovery.Origin", DocumentText.Resource(OriginKey(asset))));
            facts.Add(Fact("Recovery.Duplicate", DocumentText.Resource(asset.IsDuplicate ? "Recovery.Yes" : "Recovery.No")));
            facts.Add(Fact("Recovery.Silent", DocumentText.Resource(asset.IsSilent ? "Recovery.Yes" : "Recovery.No")));
            facts.Add(Fact("Recovery.Description", DocumentText.Raw(asset.Description)));
            facts.Add(Fact("Recovery.OrphanedBytes", DocumentText.Resource("Recovery.Bytes", source.OrphanedBytes)));
            return new StructuredDocument(_domain, DocumentText.Raw(DisplayName), facts: facts,
                note: DocumentText.Resource(asset.Kind == CarvedKind.Shape ? "Recovery.ShapeNote" : "Recovery.CandidateNote"));
        }
        facts.Add(Fact("Recovery.Error", DocumentText.Raw(_error ?? string.Empty)));
        return new StructuredDocument(_domain, DocumentText.Resource("Recovery.SourceFailed"), facts: facts);
    }

    /// <summary>Maps portable provenance to a live display label.</summary>
    /// <param name="asset">The original scanned candidate.</param>
    /// <returns>The application resource key for free-block or unreferenced-gap provenance.</returns>
    private static string OriginKey(CarvedAsset asset) => asset.Origin == CarvedOrigin.FreeBlock
        ? "Recovery.FreeBlock" : "Recovery.Gap";

    /// <summary>Formats known timing without wrapping hours or altering any exported machine fields.</summary>
    /// <param name="duration">The original recovered WAVE's admitted nonnegative duration.</param>
    /// <returns>The same localized minute/second or hour/minute/second form used by Audio thumbnails.</returns>
    private string FormatDuration(TimeSpan duration) => duration.TotalHours >= 1
        ? string.Format(_catalog.Culture, "{0}:{1:00}:{2:00}", (long)duration.TotalHours, duration.Minutes, duration.Seconds)
        : string.Format(_catalog.Culture, "{0}:{1:00}", (long)duration.TotalMinutes, duration.Seconds);

    /// <summary>Creates one immutable localized field label and copied value.</summary>
    /// <param name="key">The label's application resource.</param>
    /// <param name="value">The invariant or localized display value.</param>
    /// <returns>The metadata-only structured row.</returns>
    private static DocumentProperty Fact(string key, DocumentText value) => new(DocumentText.Resource(key), value);
}
