using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>Indexes every sound in an installed game: container chunks, loose files and recoveries.</summary>
public static class AudioCatalog
{
    /// <summary>Lists every container holding sounds plus the loose files.</summary>
    public static IReadOnlyList<AudioSource> Scan(
        string openedRoot, CancellationToken cancellationToken = default)
    {
        var root = GameTextureLibrary.FindInstalledRoot(openedRoot);
        var sources = new List<AudioSource>();
        var loose = new List<AudioRef>();

        foreach (var file in AudioFileIndex.Enumerate(root, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                // Identify from a twelve-byte header before committing to the payload. The sweep walks
                // every audio candidate in the install, so reading each one in full merely to test two
                // signatures made peak memory scale with the corpus rather than with the file actually
                // wanted. Twelve bytes covers both checks: RIFF/WAVE needs twelve, the OMT tag eight.
                Span<byte> header = stackalloc byte[12];
                int probed;
                using (var probe = File.OpenRead(file))
                {
                    probed = probe.ReadAtLeast(header, header.Length, false);
                }

                var isWave = probed >= 12 && WaveFile.IsWave(header);
                var isOmt = !isWave && probed >= 8 && OmtFile.IsOmt(header[..8]);
                if (!isWave && !isOmt)
                {
                    continue;
                }

                var data = File.ReadAllBytes(file);
                if (isWave)
                {
                    loose.Add(DescribeLoose(root, file, data));
                    continue;
                }

                var live = ReadLive(file, data);
                if (live.Count > 0)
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

    /// <summary>Carves a container's free space and keeps what decoded as a sound.</summary>
    /// <remarks>Expensive; call per container on demand, never across the install during a scan.</remarks>
    public static IReadOnlyList<AudioRef> Recover(string omtPath, ReadOnlySpan<byte> data)
    {
        var found = new List<AudioRef>();

        foreach (var asset in OmtCarver.Carve(data))
        {
            if (asset.Kind != CarvedKind.Wave)
            {
                continue;
            }

            var payload = data.Slice(asset.Offset, asset.Length);
            found.Add(new AudioRef
            {
                Origin = AudioOrigin.Recovered,
                SourcePath = omtPath,
                Name = asset.SuggestedName,
                Offset = asset.Offset,
                Length = asset.Length,
                IsDuplicateOfLiveChunk = asset.IsDuplicate,
                IsSilent = asset.IsSilent,
                Info = Describe(payload)
            });
        }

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

    internal static AudioRef DescribeLoose(string root, string path, ReadOnlySpan<byte> payload)
    {
        var relative = Path.GetRelativePath(root, path);
        return new AudioRef
        {
            Origin = AudioOrigin.LooseFile,
            SourcePath = path,
            RelativePath = relative,
            Name = Path.GetFileNameWithoutExtension(path),
            Length = payload.Length,
            Info = Describe(payload)
        };
    }

    /// <summary>Projects one already-read WAVE into legacy catalog facts and optional display timing.</summary>
    /// <param name="payload">The existing scan's complete WAVE bytes; no additional read or decode is performed.</param>
    /// <returns>Parsed catalog metadata, or null for the same malformed inputs rejected before display timing was added.</returns>
    private static AudioInfo? Describe(ReadOnlySpan<byte> payload)
    {
        try
        {
            var wave = WaveFile.Read(payload);
            return new AudioInfo(
                wave.Format,
                wave.Duration,
                wave.FrameCount,
                wave.Loops.Count,
                wave.Cues.Count,
                WaveLoopRenderer.CanRender(wave)) { DisplayDuration = wave.DisplayDuration };
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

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
