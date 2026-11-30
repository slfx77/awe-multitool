using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Media;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>Indexes every sound in an installed game: container chunks, loose files and recoveries.</summary>
public static class AudioCatalog
{
    /// <summary>Lists the existing indexed-sound catalog without adding unscanned recovery candidates.</summary>
    /// <param name="openedRoot">The opened directory used to resolve the installed-game root.</param>
    /// <param name="cancellationToken">Cancels discovery and live-sound metadata reads.</param>
    /// <returns>Name-ordered banks containing indexed audio, followed by the loose-file group.</returns>
    /// <exception cref="OperationCanceledException">The discovery request was canceled.</exception>
    public static IReadOnlyList<AudioSource> Scan(string openedRoot, CancellationToken cancellationToken = default) =>
        Scan(openedRoot, includeRecoveryCandidates: false, cancellationToken);

    /// <summary>Lists containers holding indexed sounds and loose files, optionally retaining containers for explicit recovery.</summary>
    /// <param name="openedRoot">The opened directory used to resolve the installed-game root.</param>
    /// <param name="cancellationToken">Cancels discovery, directory reads and live-sound metadata inspection.</param>
    /// <param name="includeRecoveryCandidates">Whether valid OMT containers without indexed sounds remain available
    /// for a later explicit recovery request. Their inclusion does not establish that recoverable sounds exist.</param>
    /// <returns>Name-ordered containers followed by the existing loose-file group; candidate containers have no live sounds.</returns>
    /// <remarks>Discovery never carves free space. The original overload retains the indexed-sound-only catalog.</remarks>
    /// <exception cref="OperationCanceledException">The discovery request was canceled.</exception>
    public static IReadOnlyList<AudioSource> Scan(
        string openedRoot, bool includeRecoveryCandidates, CancellationToken cancellationToken) =>
        Scan(openedRoot, includeRecoveryCandidates, includeLooseMediaCandidates: false, cancellationToken);

    /// <summary>Optionally includes loose audio filename hints without running codecs or changing existing scan defaults.</summary>
    /// <param name="openedRoot">The opened directory used to resolve the installed-game root.</param>
    /// <param name="includeRecoveryCandidates">Whether valid OMT banks without indexed audio remain available for explicit recovery.</param>
    /// <param name="includeLooseMediaCandidates">Whether additional audio filename hints await native or fallback decoder admission.</param>
    /// <param name="cancellationToken">Cancels directory traversal and bounded metadata reads.</param>
    /// <returns>The original name-ordered banks and final loose group, optionally including unprobed encoded candidates.</returns>
    /// <remarks>WAVE and OMT magic retain precedence. Other loose candidates retain unknown metadata; discovery reads
    /// only the existing twelve-byte prefix and file length, never sample data, native codecs or external processes.</remarks>
    /// <exception cref="OperationCanceledException">The source scan was canceled.</exception>
    public static IReadOnlyList<AudioSource> Scan(string openedRoot, bool includeRecoveryCandidates,
        bool includeLooseMediaCandidates, CancellationToken cancellationToken)
    {
        var root = GameTextureLibrary.FindInstalledRoot(openedRoot, cancellationToken);
        var sources = new List<AudioSource>();
        var loose = new List<AudioRef>();

        Span<byte> header = stackalloc byte[12];
        var files = includeLooseMediaCandidates
            ? AudioFileIndex.EnumerateSupportedAudio(root, cancellationToken)
            : AudioFileIndex.Enumerate(root, cancellationToken);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                // Metadata cursors skip sample bodies and retain the same source handle for every chunk.
                using var source = File.OpenRead(file);
                var probed = source.ReadAtLeast(header, header.Length, false);
                source.Position = 0;
                var isWave = probed >= 12 && WaveFile.IsWave(header);
                var isOmt = !isWave && probed >= 8 && OmtFile.IsOmt(header[..8]);
                if (!isWave && !isOmt)
                {
                    if (includeLooseMediaCandidates && AudioCandidateFormats.IsEncodedCandidatePath(file))
                    {
                        if (source.Length > int.MaxValue)
                            throw new IOException("The audio payload exceeds the supported signed 32-bit length.");
                        loose.Add(LooseReference(root, file, (int)source.Length, null) with
                        {
                            PayloadKind = AudioPayloadKind.EncodedCandidate
                        });
                    }
                    continue;
                }
                if (isWave)
                {
                    loose.Add(DescribeLoose(root, file, source, cancellationToken));
                    continue;
                }

                var live = ReadLive(file, source, cancellationToken);
                if (live.Count > 0 || includeRecoveryCandidates)
                {
                    sources.Add(new AudioSource
                    {
                        Path = file,
                        DisplayName = Path.GetFileName(file),
                        IsLooseFiles = false,
                        Live = live,
                        Duration = Total(live)
                    });
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // A malformed or inaccessible candidate must not hide the other sounds in the install.
            }
        }

        // By name, matching every other browser in the app.
        sources.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));

        // Keep the pseudo-container last: it reads as the files outside the container catalogue.
        if (loose.Count > 0)
        {
            loose.Sort((a, b) => string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase));
            sources.Add(new AudioSource
            {
                Path = "",
                DisplayName = "Loose files",
                IsLooseFiles = true,
                Live = loose,
                Duration = Total(loose)
            });
        }

        return sources;
    }

    /// <summary>Lists the <c>Wave</c> chunks a container's directory names.</summary>
    public static IReadOnlyList<AudioRef> ReadLive(string omtPath, ReadOnlySpan<byte> data)
    {
        var found = new List<AudioRef>();

        foreach (var entry in OmtFile.GetFileList(data))
        {
            if (entry.Directory != OmtFile.WaveType)
            {
                continue;
            }

            var payload = data.Slice((int)entry.Offset, (int)entry.Size);
            found.Add(new AudioRef
            {
                Origin = AudioOrigin.LiveChunk,
                SourcePath = omtPath,
                Name = entry.Name,
                ChunkId = entry.Id,
                Offset = (int)entry.Offset,
                Length = (int)entry.Size,
                Info = Describe(payload)
            });
        }

        return found;
    }

    /// <summary>Indexes live audio through a retained container handle without loading its sound payloads.</summary>
    /// <param name="omtPath">The original catalog source path.</param>
    /// <param name="source">The borrowed file whose complete container begins at position zero.</param>
    /// <param name="cancellationToken">Cancels directory and per-sound metadata reads.</param>
    /// <returns>The same ordered occurrence identities and metadata as the span overload.</returns>
    public static IReadOnlyList<AudioRef> ReadLive(string omtPath, FileStream source,
        CancellationToken cancellationToken = default)
    {
        var found = new List<AudioRef>();
        foreach (var entry in OmtFile.Read(source, cancellationToken).Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Directory != OmtFile.WaveType) continue;
            using var payload = new ReadOnlyFileRangeStream(source.SafeFileHandle, entry.Offset, entry.Size);
            found.Add(new AudioRef
            {
                Origin = AudioOrigin.LiveChunk,
                SourcePath = omtPath,
                Name = entry.Name,
                ChunkId = entry.Id,
                Offset = (int)entry.Offset,
                Length = (int)entry.Size,
                Info = Describe(payload, cancellationToken)
            });
        }
        return found;
    }

    /// <summary>Carves a container's free space and keeps what decoded as a sound.</summary>
    /// <remarks>Expensive; call per container on demand, never across the install during a scan.</remarks>
    public static IReadOnlyList<AudioRef> Recover(string omtPath, ReadOnlySpan<byte> data) =>
        Recover(omtPath, new BorrowedBinaryReader(data));

    /// <summary>Recovers sound metadata through bounded reads without retaining the container bytes.</summary>
    /// <param name="omtPath">The source path used in each recovered occurrence's identity.</param>
    /// <param name="stream">The borrowed seekable stream positioned at the container start.</param>
    /// <param name="cancellationToken">Cancels scanning, decoder validation and duplicate detection.</param>
    /// <returns>Recovered sound references with the same metadata, provenance and flags as the span path.</returns>
    /// <remarks>The incoming position is restored and the caller retains stream ownership.</remarks>
    public static IReadOnlyList<AudioRef> Recover(string omtPath, Stream stream,
        CancellationToken cancellationToken = default)
    {
        var reader = new BorrowedBinaryReader(stream, cancellationToken);
        var incomingPosition = stream.Position;
        try { return Recover(omtPath, reader); }
        finally { stream.Position = incomingPosition; }
    }

    /// <summary>Projects the common mixed-asset carving result without changing sound occurrence identity.</summary>
    /// <param name="omtPath">The original source pathname.</param>
    /// <param name="reader">The bounded container, borrowed for the duration of the call.</param>
    /// <returns>Audio metadata only; sample payloads remain in the source.</returns>
    private static List<AudioRef> Recover(string omtPath, BorrowedBinaryReader reader)
    {
        var found = new List<AudioRef>();
        foreach (var asset in OmtCarver.Carve(reader))
        {
            reader.CheckCancellation();
            if (asset.Kind != CarvedKind.Wave) continue;
            found.Add(new AudioRef
            {
                Origin = AudioOrigin.Recovered,
                SourcePath = omtPath,
                Name = asset.SuggestedName,
                Offset = asset.Offset,
                Length = asset.Length,
                IsDuplicateOfLiveChunk = asset.IsDuplicate,
                IsSilent = asset.IsSilent,
                Info = Describe(WaveFile.Read(reader.Slice(asset.Offset, asset.Length)))
            });
        }
        reader.CheckCancellation();
        return found;
    }

    /// <summary>
    ///     Reads the bytes for one sound out of its container. An OMT <c>Wave</c> chunk is a complete
    ///     RIFF file, so these bytes are directly playable with no decoding step.
    /// </summary>
    public static byte[] ReadPayload(AudioRef item)
    {
        ArgumentNullException.ThrowIfNull(item);

        using var handle = File.OpenHandle(item.SourcePath);
        return AudioPayloadReader.ReadExactly(handle, item.Offset, item.Length);
    }

    /// <summary>Describes existing borrowed bytes with the original loose-file identity and layout.</summary>
    /// <param name="root">The opened source root.</param>
    /// <param name="path">The original source pathname.</param>
    /// <param name="payload">The borrowed complete WAVE payload.</param>
    /// <returns>The same reference used by source browsing and output planning.</returns>
    internal static AudioRef DescribeLoose(string root, string path, ReadOnlySpan<byte> payload) =>
        LooseReference(root, path, payload.Length, Describe(payload));

    /// <summary>Describes a loose sound without reading sample data into a managed buffer.</summary>
    /// <param name="root">The opened source root.</param>
    /// <param name="path">The original source pathname.</param>
    /// <param name="payload">A borrowed seekable WAVE stream positioned at the payload start.</param>
    /// <param name="cancellationToken">Cancels metadata reads without taking ownership of the stream.</param>
    /// <returns>The original reference and nullable malformed-input metadata.</returns>
    internal static AudioRef DescribeLoose(string root, string path, Stream payload,
        CancellationToken cancellationToken = default)
    {
        var length = payload.Length - payload.Position;
        if (length > int.MaxValue)
            throw new IOException("The audio payload exceeds the supported signed 32-bit length.");
        return LooseReference(root, path, (int)length, Describe(payload, cancellationToken));
    }

    /// <summary>Projects source identity independently of how metadata was read.</summary>
    /// <param name="root">The original catalog root.</param>
    /// <param name="path">The source file retaining its exact relative path.</param>
    /// <param name="length">The declared captured payload length.</param>
    /// <param name="info">Parsed metadata, or null for the existing malformed-input policy.</param>
    /// <returns>A loose-file reference carrying no sample bytes.</returns>
    private static AudioRef LooseReference(string root, string path, int length, AudioInfo? info) => new()
    {
        Origin = AudioOrigin.LooseFile,
        SourcePath = path,
        RelativePath = Path.GetRelativePath(root, path),
        Name = Path.GetFileNameWithoutExtension(path),
        Length = length,
        Info = info
    };

    /// <summary>Projects one already-read WAVE into legacy catalog facts and optional display timing.</summary>
    /// <param name="payload">The existing scan's complete WAVE bytes; no additional read or decode is performed.</param>
    /// <returns>Parsed catalog metadata, or null for the same malformed inputs rejected before display timing was added.</returns>
    private static AudioInfo? Describe(ReadOnlySpan<byte> payload)
    {
        try
        {
            return Describe(WaveFile.Read(payload));
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Preserves nullable catalog facts while reading only bounded WAVE metadata.</summary>
    /// <param name="payload">The borrowed seekable payload.</param>
    /// <param name="cancellationToken">Cancels metadata access; cancellation is never treated as malformed audio.</param>
    /// <returns>The same optional metadata as the span path.</returns>
    private static AudioInfo? Describe(Stream payload, CancellationToken cancellationToken)
    {
        try { return Describe(WaveFile.Read(payload, cancellationToken)); }
        catch (Exception error) when (error is InvalidDataException or ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>Projects parsed metadata into unchanged catalog duration and playback eligibility fields.</summary>
    /// <param name="wave">The format-specific metadata parsed without retaining sample bytes.</param>
    /// <returns>Legacy facts plus explicit optional display timing.</returns>
    private static AudioInfo Describe(WaveFile wave) => new(wave.Format, wave.Duration, wave.FrameCount,
        wave.Loops.Count, wave.Cues.Count, WaveLoopRenderer.CanRender(wave))
    { DisplayDuration = wave.DisplayDuration };

    private static TimeSpan Total(IReadOnlyList<AudioRef> sounds)
    {
        var total = TimeSpan.Zero;
        foreach (var sound in sounds)
        {
            total += sound.Info?.Duration ?? TimeSpan.Zero;
        }

        return total;
    }
}
