using System.Globalization;
using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Supplies indexed audio facts to the shared native list and music-note tile.</summary>
internal sealed class AudioEntryRow : ThumbnailTile
{
    private IStringCatalog _catalog;
    private Func<bool>? _readCheck;
    private Action<bool>? _writeCheck;

    /// <summary>Creates a metadata-only tile without opening a file, decoder or persistent artwork cache.</summary>
    /// <param name="reference">The exact live, loose or recovered occurrence.</param>
    /// <param name="catalog">The current application display catalog.</param>
    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    internal AudioEntryRow(AudioRef reference, IStringCatalog catalog)
    {
        Reference = reference;
        _catalog = catalog;
        DisplayName = reference.Origin == AudioOrigin.LooseFile
            ? Path.GetFileName(reference.RelativePath.Length > 0 ? reference.RelativePath : reference.SourcePath)
            : reference.Name;
    }

    /// <summary>The retained occurrence used by the existing preview and export workflows.</summary>
    internal AudioRef Reference { get; }
    /// <summary>Shows the shared export checkbox only while this exact occurrence belongs to the current catalog.</summary>
    public override bool CanCheck => _readCheck is not null;
    /// <summary>Forwards checks to the source-owned selection independently of native preview focus.</summary>
    public override bool IsChecked
    {
        get => _readCheck?.Invoke() == true;
        set => _writeCheck?.Invoke(value);
    }

    /// <summary>Binds this retained row to its catalog's shared selection rules without copying check state.</summary>
    /// <param name="read">Reads the current exact occurrence's state.</param>
    /// <param name="write">Applies a user check after the owning catalog validates its generation.</param>
    internal void BindExportCheck(Func<bool> read, Action<bool> write)
    {
        _readCheck = read;
        _writeCheck = write;
        RefreshMetadata();
        NotifyCheckStateChanged();
    }

    /// <summary>Refreshes existing list and thumbnail bindings after a bank or leaf rule changes.</summary>
    internal void RefreshExportCheck() => NotifyCheckStateChanged();

    /// <summary>Detaches retired rows so delayed native check events cannot act on a newer catalog.</summary>
    internal void ClearExportCheck()
    {
        _readCheck = null;
        _writeCheck = null;
        RefreshMetadata();
        NotifyCheckStateChanged();
    }
    /// <summary>No artwork producer is registered for these sources, so realization performs no decoder work.</summary>
    public override bool CanRequestThumbnail => false;
    /// <summary>A music note denotes absent artwork without marking the sound as a failed image.</summary>
    public override string NoArtworkGlyph => "\uE8D6";
    /// <summary>The declared duration, including explicit unknown timing and a valid zero-length sound.</summary>
    public override string Caption => Reference.Info?.DisplayDuration is { } duration
        ? FormatDuration(duration) : _catalog.GetString("AudioBrowser.DurationUnknown");
    /// <summary>Retains the original list's format and loop information in the wider native row.</summary>
    public override string ListCaption => Reference.Info is not { } info
        ? _catalog.GetString("AudioBrowser.HeaderUnreadable")
        : _catalog.Format("AudioBrowser.ListCaption", FormatDescription(info.Format), DurationDetails,
            info.LoopCount > 0 ? _catalog.GetString("AudioBrowser.HasLoops") : string.Empty);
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

    /// <summary>Retains the list's hundredth-second timing precision while making unavailable timing explicit.</summary>
    private string DurationDetails => Reference.Info?.DisplayDuration is { } duration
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
