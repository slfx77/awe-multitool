using System.Globalization;
using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Supplies indexed audio facts and optional artwork to the shared native list and gallery.</summary>
internal sealed class AudioEntryRow : ThumbnailItem<AudioRef>
{
    private IStringCatalog _catalog;
    private MediaFileMetadata? _previewMetadata;

    /// <summary>Prefers facts verified by interactive preparation over optional background artwork metadata.</summary>
    private MediaFileMetadata? KnownMedia => _previewMetadata ?? MediaMetadata;

    /// <summary>Preserves authored RIFF timing and uses admitted decoder timing for encoded candidates.</summary>
    private TimeSpan? KnownDuration => Reference.PayloadKind == AudioPayloadKind.EncodedCandidate
        ? KnownMedia?.Duration : Reference.Info?.DisplayDuration;

    /// <summary>Creates a retained tile without opening a file, decoder or persistent artwork cache.</summary>
    /// <param name="reference">The exact live, loose or recovered occurrence.</param>
    /// <param name="catalog">The current application display catalog.</param>
    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    internal AudioEntryRow(AudioRef reference, IStringCatalog catalog)
    {
        Reference = reference;
        _catalog = catalog;
        if (reference.Origin == AudioOrigin.LooseFile)
        {
            var path = reference.RelativePath.Length > 0 ? reference.RelativePath : reference.SourcePath;
            DisplayName = Path.GetFileName(path);
        }
        else
        {
            DisplayName = reference.Name;
        }
    }

    /// <summary>The borrowed catalog identity used to reject stale artwork requests without owning another lease.</summary>
    internal BrowserSnapshot? ArtworkSnapshot { get; set; }

    /// <summary>Requests optional artwork only for a bounded WAVE occurrence or explicit encoded candidate.</summary>
    public override bool CanRequestThumbnail => AudioArtworkProducer.CanRequestThumbnail(Reference);
    /// <summary>A music note denotes absent artwork without marking the sound as a failed image.</summary>
    public override string NoArtworkGlyph => "\uE8D6";
    /// <summary>The declared duration, including explicit unknown timing and a valid zero-length sound.</summary>
    public override string Caption => KnownDuration is { } duration
        ? FormatDuration(duration) : _catalog.GetString("AudioBrowser.DurationUnknown");
    /// <summary>Retains the original list's format and loop information in the wider native row.</summary>
    public override string ListCaption
    {
        get
        {
            if (Reference.Info is not { } info)
            {
                if (Reference.PayloadKind != AudioPayloadKind.EncodedCandidate)
                    return _catalog.GetString("AudioBrowser.HeaderUnreadable");
                return KnownMedia is { } media
                    ? _catalog.Format("AudioBrowser.EncodedCaption", DurationDetails, media.AudioTrackCount)
                    : _catalog.GetString("AudioBrowser.EncodedPending");
            }
            return _catalog.Format("AudioBrowser.ListCaption", FormatDescription(info.Format), DurationDetails,
                info.LoopCount > 0 ? _catalog.GetString("AudioBrowser.HasLoops") : string.Empty);
        }
    }
    /// <summary>Distinguishes loose source files and explicit recovery in both layouts.</summary>
    public override string Badge => Reference.Origin switch
    {
        AudioOrigin.Recovered => _catalog.GetString("AudioBrowser.Recovered"),
        AudioOrigin.LooseFile => _catalog.GetString("AudioBrowser.Loose"),
        _ => string.Empty
    };

    /// <summary>Retains existing name/relative-path search and exposes available container identifiers.</summary>
    internal IEnumerable<string?> SearchFields
    {
        get
        {
            yield return DisplayName;
            yield return Reference.Name;
            yield return Reference.RelativePath;
            if (Reference.Origin == AudioOrigin.LooseFile) yield break;
            if (Reference.ChunkId >= 0) yield return Reference.ChunkId.ToString(CultureInfo.InvariantCulture);
            if (Reference.Offset >= 0) yield return string.Create(CultureInfo.InvariantCulture, $"0x{Reference.Offset:X}");
        }
    }

    /// <summary>Includes complete paths, all original row facts, source provenance and scan-time audio metadata.</summary>
    public override string Metadata
    {
        get
        {
            List<string> facts = [DisplayName, Reference.SourcePath, ListCaption];
            if (Reference.RelativePath.Length > 0) facts.Add(Reference.RelativePath);
            facts.Add(Fact("Fact.Source", _catalog.GetString(Reference.Origin switch
            {
                AudioOrigin.Recovered => "AudioBrowser.Recovered",
                AudioOrigin.LooseFile => "AudioBrowser.Loose",
                _ => "AudioBrowser.Live"
            })));
            facts.Add(Fact("Fact.Duration", DurationDetails));
            facts.Add(Fact("Fact.Storedbytes", Reference.Length.ToString("N0", _catalog.Culture)));
            if (Reference.Origin != AudioOrigin.LooseFile)
            {
                if (Reference.ChunkId >= 0) facts.Add(Fact("Fact.Chunkid", Reference.ChunkId.ToString(_catalog.Culture)));
                facts.Add(Fact("AudioBrowser.Offset", string.Create(CultureInfo.InvariantCulture, $"0x{Reference.Offset:X}")));
            }
            if (Reference.Info is { } info)
            {
                facts.Add(Fact("Fact.Format", FormatDescription(info.Format)));
                facts.Add(Fact("AudioBrowser.Frames", info.DisplayDuration is not null && info.FrameCount >= 0
                    ? info.FrameCount.ToString("N0", _catalog.Culture) : _catalog.GetString("AudioBrowser.ValueUnknown")));
                facts.Add(Fact("AudioBrowser.Loops", info.LoopCount.ToString("N0", _catalog.Culture)));
                facts.Add(Fact("AudioBrowser.Cues", info.CueCount.ToString("N0", _catalog.Culture)));
            }
            else if (KnownMedia is { } media)
                facts.Add(Fact("AudioBrowser.AudioTracks", media.AudioTrackCount.ToString("N0", _catalog.Culture)));
            return string.Join(Environment.NewLine, facts);
        }
    }

    /// <summary>Refreshes retained bindings without selecting the sound or changing native playback.</summary>
    /// <param name="catalog">The current display catalog.</param>
    internal void SetDisplayCatalog(IStringCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        RefreshMetadata();
    }

    /// <summary>Updates retained list and gallery facts after successful native playback preparation.</summary>
    /// <param name="metadata">The admitted source's track counts and optional duration.</param>
    internal void SetPreviewMetadata(MediaFileMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        _previewMetadata = metadata;
        RefreshMetadata();
    }

    /// <summary>Retains the list's hundredth-second timing precision while making unavailable timing explicit.</summary>
    private string DurationDetails => KnownDuration is { } duration
        ? _catalog.Format("AudioBrowser.DurationSeconds", duration.TotalSeconds)
        : _catalog.GetString("AudioBrowser.DurationUnknown");

    /// <summary>Localizes format display units while retaining the decoder's invariant codec identifier.</summary>
    /// <param name="format">The original scan-time format fields.</param>
    /// <returns>The complete sample-rate, channel, bit-depth and codec description.</returns>
    private string FormatDescription(WaveFormat format) => _catalog.Format("AudioBrowser.Format",
        format.SampleRate, format.Channels,
        format.BitsPerSample > 0 ? _catalog.Format("AudioBrowser.BitDepth", format.BitsPerSample) : string.Empty,
        format.Tag == WaveFormatTag.Unknown ? _catalog.GetString("AudioBrowser.CodecUnknown") : format.Tag.ToString());

    /// <summary>Formats a duration without wrapping hours or changing machine output fields.</summary>
    /// <param name="duration">A validated nonnegative scan-time duration.</param>
    /// <returns>Minute/second timing, including hours when present.</returns>
    private string FormatDuration(TimeSpan duration) => duration.TotalHours >= 1
        ? string.Format(_catalog.Culture, "{0}:{1:00}:{2:00}", (long)duration.TotalHours, duration.Minutes, duration.Seconds)
        : string.Format(_catalog.Culture, "{0}:{1:00}", (long)duration.TotalMinutes, duration.Seconds);

    /// <summary>Formats one localized label with its display-only value.</summary>
    /// <param name="key">The invariant label resource key.</param>
    /// <param name="value">The displayed metadata value.</param>
    /// <returns>A complete accessible metadata line.</returns>
    private string Fact(string key, string value) =>
        _catalog.Format("AudioBrowser.Fact", _catalog.GetString(key), value);
}
