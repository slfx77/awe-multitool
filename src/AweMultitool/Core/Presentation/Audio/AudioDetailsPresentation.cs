using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Presentation.Audio;

/// <summary>Snapshots authored WAVE details into shared presentation without retaining sample bytes or controlling playback.</summary>
internal static class AudioDetailsPresentation
{
    /// <summary>Preserves one exact source occurrence and its parsed facts, loops, markers, credits and contextual notes.</summary>
    /// <param name="reference">The selected catalog occurrence; its reference identity is retained independently of its label.</param>
    /// <param name="wave">Metadata parsed from the selected original bytes.</param>
    /// <param name="sourceIdentity">The caller's exact source snapshot marker.</param>
    /// <param name="generation">The nonnegative source generation supplied by the existing workspace.</param>
    /// <returns>An immutable document whose resource expressions resolve against the current display catalog.</returns>
    /// <remarks>This method neither reads files nor owns the source. A new document has a new inspection binding;
    /// equal filenames, chunk IDs and offsets never make separate catalog occurrences interchangeable.</remarks>
    internal static StructuredDocument Create(AudioRef reference, WaveFile wave, object sourceIdentity, long generation)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(wave);
        var domain = new InspectionDomain(sourceIdentity, generation, reference,
            typeof(AudioDetailsPresentation), typeof(AudioRef), 1);
        var origin = reference.Origin switch
        {
            AudioOrigin.Recovered => "Audio.Details.OriginRecovered",
            AudioOrigin.LooseFile => "Audio.Details.OriginLoose",
            _ => "Audio.Details.OriginLive"
        };
        var facts = new List<DocumentProperty>
        {
            Fact("Fact.Source", DocumentText.Resource(origin)),
            Fact(reference.Origin == AudioOrigin.LooseFile ? "Fact.File" : "Audio.Details.Container",
                DocumentText.Raw(reference.Origin == AudioOrigin.LooseFile
                    ? reference.RelativePath : Path.GetFileName(reference.SourcePath)))
        };
        if (reference.ChunkId >= 0)
            facts.Add(Fact("Fact.Chunkid", DocumentText.Resource("Audio.Details.Number", reference.ChunkId)));
        facts.Add(Fact("Fact.Format", Format(wave.Format)));
        facts.Add(Fact("Fact.Duration", wave.DisplayDuration is { } duration
            ? DocumentText.Resource("Audio.Details.Seconds", duration.TotalSeconds)
            : DocumentText.Resource("Audio.Details.DurationUnknown")));
        if (wave.FrameCount > 0)
            facts.Add(Fact("Fact.Frames", DocumentText.Resource("Audio.Details.Count", wave.FrameCount)));
        facts.Add(Fact("Fact.Chunkbytes", DocumentText.Resource("Audio.Details.Count", reference.Length)));
        facts.Add(Fact("Fact.Chunks", DocumentText.Raw(string.Join(", ", wave.ChunkOrder))));

        return new StructuredDocument(domain, DocumentText.Raw(reference.Name), new InspectionTarget(domain, 0),
            facts: facts, note: Note(reference, wave), sections: Sections(wave));
    }

    /// <summary>Builds the existing compact format caption with live numeric formatting and invariant known codec identifiers.</summary>
    /// <param name="format">The selected sound's original format fields.</param>
    /// <returns>A deferred display expression also suitable for the active player's format caption.</returns>
    internal static DocumentText Format(WaveFormat format)
        => DocumentText.Resource("Audio.Details.Format", format.SampleRate, format.Channels,
            format.BitsPerSample > 0 ? DocumentText.Resource("Audio.Details.BitDepth", format.BitsPerSample) : DocumentText.Raw(""),
            format.Tag == WaveFormatTag.Unknown ? DocumentText.Resource("Audio.Details.CodecUnknown") : DocumentText.Raw(format.Tag.ToString()));

    /// <summary>Presents an encoded loose source without inventing WAVE format, loops, cues or sample counts.</summary>
    /// <param name="reference">The explicit encoded candidate from the retained catalog.</param>
    /// <param name="metadata">Admitted track and timing facts, or null before the common decoder probe completes.</param>
    /// <param name="sourceIdentity">The exact retained source marker.</param>
    /// <param name="generation">The source generation used to reject stale inspection results.</param>
    /// <returns>A source-bound document with explicit unknown timing until it has been measured.</returns>
    /// <exception cref="ArgumentException">The reference is not an encoded loose candidate.</exception>
    internal static StructuredDocument CreateEncoded(AudioRef reference, MediaFileMetadata? metadata,
        object sourceIdentity, long generation)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (reference.Origin != AudioOrigin.LooseFile || reference.PayloadKind != AudioPayloadKind.EncodedCandidate)
            throw new ArgumentException("Encoded details require a loose encoded candidate.", nameof(reference));
        var domain = new InspectionDomain(sourceIdentity, generation, reference,
            typeof(AudioDetailsPresentation), typeof(AudioRef), 1);
        List<DocumentProperty> facts =
        [
            Fact("Fact.Source", DocumentText.Resource("Audio.Details.OriginLoose")),
            Fact("Fact.File", DocumentText.Raw(reference.RelativePath)),
            Fact("Fact.Duration", metadata?.Duration is { } duration
                ? DocumentText.Resource("Audio.Details.Seconds", duration.TotalSeconds)
                : DocumentText.Resource("Audio.Details.DurationUnknown")),
            Fact("Fact.Storedbytes", DocumentText.Resource("Audio.Details.Count", reference.Length))
        ];
        if (metadata is not null)
            facts.Add(Fact("AudioBrowser.AudioTracks", DocumentText.Resource("Audio.Details.Count", metadata.AudioTrackCount)));
        return new StructuredDocument(domain, DocumentText.Raw(Path.GetFileName(reference.RelativePath)),
            new InspectionTarget(domain, 0), facts: facts);
    }

    /// <summary>Formats only verified track facts, without treating a filename suffix as a decoded codec.</summary>
    /// <param name="metadata">Current admitted facts, or null while format admission is pending.</param>
    /// <returns>A live-localizable caption for the existing player.</returns>
    internal static DocumentText EncodedFormat(MediaFileMetadata? metadata) => metadata is null
        ? DocumentText.Resource("AudioBrowser.EncodedPending")
        : DocumentText.Resource("AudioBrowser.EncodedFormat", metadata.AudioTrackCount);

    /// <summary>Yields nonempty sections in the existing loop, marker and credit order without flattening their headings.</summary>
    /// <param name="wave">The parsed metadata whose rows are copied by the document constructors.</param>
    /// <returns>At most three sections with bounded immutable property collections.</returns>
    private static IEnumerable<DocumentSection> Sections(WaveFile wave)
    {
        if (wave.Loops.Count > 0)
            yield return new DocumentSection(DocumentText.Resource("Gui.AudioTab.Loop.Text"), Loops(wave));
        if (wave.Cues.Count > 0)
            yield return new DocumentSection(DocumentText.Resource("Gui.AudioTab.Markers.Text"), Cues(wave));
        if (wave.Info.Count > 0)
            yield return new DocumentSection(DocumentText.Resource("Gui.AudioTab.Credits.Text"), Credits(wave));
    }

    /// <summary>Retains inclusive authored frame endpoints and their matching seconds, without converting the end to a half-open value.</summary>
    /// <param name="wave">The selected loops and their original sample rate.</param>
    /// <returns>One deferred row per original loop, preserving order and finite/infinite repeat meaning.</returns>
    private static IEnumerable<DocumentProperty> Loops(WaveFile wave)
    {
        foreach (var loop in wave.Loops)
        {
            var repetitions = loop.IsInfinite ? DocumentText.Resource("Audio.Details.RepeatsForever")
                : DocumentText.Resource("Audio.Details.RepeatCount", loop.PlayCount);
            var value = wave.Format.SampleRate > 0
                ? DocumentText.Resource("Audio.Details.LoopWithSeconds", loop.Start, loop.End,
                    loop.Start / (double)wave.Format.SampleRate, loop.End / (double)wave.Format.SampleRate, repetitions)
                : DocumentText.Resource("Audio.Details.LoopFrames", loop.Start, loop.End, repetitions);
            yield return Fact("Fact.Region", value);
        }
    }

    /// <summary>Preserves authored cue labels exactly, supplying a localized ID fallback only when no label exists.</summary>
    /// <param name="wave">The ordered parsed cue metadata.</param>
    /// <returns>Original cue labels paired with localized frame positions.</returns>
    private static IEnumerable<DocumentProperty> Cues(WaveFile wave)
    {
        foreach (var cue in wave.Cues)
            yield return new DocumentProperty(string.IsNullOrEmpty(cue.Label)
                    ? DocumentText.Resource("Audio.Details.Cue", cue.Id) : DocumentText.Raw(cue.Label),
                DocumentText.Resource("Audio.Details.CueFrame", cue.Position));
    }

    /// <summary>Localizes recognized RIFF INFO field names while preserving unknown keys and all parsed values.</summary>
    /// <param name="wave">The parsed INFO entries, in their original dictionary order.</param>
    /// <returns>Credit properties without formatting or translating source text.</returns>
    private static IEnumerable<DocumentProperty> Credits(WaveFile wave)
    {
        foreach (var (tag, value) in wave.Info)
        {
            var key = tag switch
            {
                "ICRD" => "Audio.Details.CreditCreated",
                "IENG" => "Audio.Details.CreditEngineer",
                "ISFT" => "Audio.Details.CreditSoftware",
                "ISBJ" => "Audio.Details.CreditSubject",
                "INAM" => "Audio.Details.CreditName",
                "IART" => "Audio.Details.CreditArtist",
                "ICMT" => "Audio.Details.CreditComment",
                _ => null
            };
            yield return new DocumentProperty(key is null ? DocumentText.Raw(tag) : DocumentText.Resource(key), DocumentText.Raw(value));
        }
    }

    /// <summary>Retains recovery provenance and the non-PCM splice limitation as independently localizable messages.</summary>
    /// <param name="reference">The selected occurrence's provenance.</param>
    /// <param name="wave">The original codec, without assuming native playback support.</param>
    /// <returns>A deferred note, or null when neither contextual condition applies.</returns>
    private static DocumentText? Note(AudioRef reference, WaveFile wave)
    {
        var recovered = reference.Origin == AudioOrigin.Recovered
            ? DocumentText.Resource("Audio.Details.RecoveredNote") : null;
        var encoded = !wave.Format.IsPcm
            ? DocumentText.Resource("Audio.Details.EncodedNote", DocumentText.Raw(wave.Format.Tag.ToString())) : null;
        return recovered is not null && encoded is not null
            ? DocumentText.Resource("Audio.Details.CombinedNotes", recovered, encoded) : recovered ?? encoded;
    }

    /// <summary>Pairs an existing catalog label with an immutable source value or deferred resource expression.</summary>
    /// <param name="key">The invariant label resource key.</param>
    /// <param name="value">The already classified raw or localized value.</param>
    /// <returns>A native property row independent of controls and source storage.</returns>
    private static DocumentProperty Fact(string key, DocumentText value) => new(DocumentText.Resource(key), value);
}
