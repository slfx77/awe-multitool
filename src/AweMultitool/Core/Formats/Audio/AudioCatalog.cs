using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Omt;
using Microsoft.Win32.SafeHandles;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>Where a sound came from, which decides how its bytes are obtained.</summary>
public enum AudioOrigin
{
    /// <summary>A <c>Wave</c> chunk the container's directory still lists.</summary>
    LiveChunk,

    /// <summary>Carved out of a container's free space; see <see cref="OmtCarver"/>.</summary>
    Recovered,

    /// <summary>A standalone RIFF WAVE file shipped outside a container.</summary>
    LooseFile,
}

/// <summary>One addressable sound. Carries no audio — reading is the caller's choice.</summary>
public sealed record AudioRef
{
    public required AudioOrigin Origin { get; init; }

    public required string SourcePath { get; init; }

    public required string Name { get; init; }

    /// <summary>
    /// Loose only: the source filename relative to the installed-game root, including its original
    /// extension. Empty for container-backed sounds.
    /// </summary>
    /// <remarks>
    /// The bare <see cref="Name"/> is not an identity in the later games: dialogue names repeat in
    /// different scene directories, and flattening them on export would silently overwrite files.
    /// </remarks>
    public string RelativePath { get; init; } = "";

    /// <summary>OMT chunk id, or -1 for a recovered payload the directory does not name.</summary>
    public int ChunkId { get; init; } = -1;

    public int Offset { get; init; }

    public int Length { get; init; }

    /// <summary>Recovered only: these bytes also exist as a live chunk in the same container.</summary>
    public bool IsDuplicateOfLiveChunk { get; init; }

    /// <summary>Recovered only: the payload decodes but holds nothing but silence.</summary>
    public bool IsSilent { get; init; }

    /// <summary>Format and metadata, read at scan time. Null when the payload will not parse.</summary>
    public AudioInfo? Info { get; init; }

    /// <summary>Stable identity for caching a rendered preview.</summary>
    public string Key => $"{SourcePath}|{(int)Origin}|{ChunkId}|{Offset}|{Name}";
}

/// <summary>
/// What a sound declares, read once at scan time so a browser need not re-parse to sort or filter.
/// </summary>
/// <param name="LoopCount">Loop regions the <c>smpl</c> chunk declares; 50 sounds in this game carry one.</param>
/// <param name="CanLoopSeamlessly">Whether <see cref="WaveLoopRenderer"/> can splice this sound.</param>
public sealed record AudioInfo(
    WaveFormat Format,
    TimeSpan Duration,
    int FrameCount,
    int LoopCount,
    int CueCount,
    bool CanLoopSeamlessly);

/// <summary>One node in a browser's source list: a container, or the loose-file group.</summary>
public sealed record AudioSource
{
    /// <summary>The container's path; empty for the loose-file group.</summary>
    public required string Path { get; init; }

    public required string DisplayName { get; init; }

    public required bool IsLooseFiles { get; init; }

    /// <summary>Sounds the container directory lists, or the loose files. Never includes recoveries.</summary>
    public required IReadOnlyList<AudioRef> Live { get; init; }

    /// <summary>Total playing time of <see cref="Live"/>.</summary>
    public TimeSpan Duration { get; init; }
}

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
                var data = File.ReadAllBytes(file);
                if (WaveFile.IsWave(data))
                {
                    loose.Add(DescribeLoose(root, file, data));
                    continue;
                }

                if (!OmtFile.IsOmt(data))
                {
                    continue;
                }

                var live = ReadLive(file, data);
                if (live.Count > 0)
                {
                    sources.Add(new AudioSource
                    {
                        Path = file,
                        DisplayName = System.IO.Path.GetFileName(file),
                        IsLooseFiles = false,
                        Live = live,
                        Duration = Total(live),
                    });
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                continue;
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
                Duration = Total(loose),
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
                Info = Describe(payload),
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
                Info = Describe(payload),
            });
        }

        return found;
    }

    /// <summary>
    /// Reads the bytes for one sound out of its container. An OMT <c>Wave</c> chunk is a complete
    /// RIFF file, so these bytes are directly playable with no decoding step.
    /// </summary>
    public static byte[] ReadPayload(AudioRef item)
    {
        ArgumentNullException.ThrowIfNull(item);

        using var handle = File.OpenHandle(item.SourcePath);
        return AudioPayloadReader.ReadExactly(handle, item.Offset, item.Length);
    }

    internal static AudioRef DescribeLoose(string root, string path, ReadOnlySpan<byte> payload)
    {
        var relative = System.IO.Path.GetRelativePath(root, path);
        return new AudioRef
        {
            Origin = AudioOrigin.LooseFile,
            SourcePath = path,
            RelativePath = relative,
            Name = System.IO.Path.GetFileNameWithoutExtension(path),
            Length = payload.Length,
            Info = Describe(payload),
        };
    }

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
                WaveLoopRenderer.CanRender(wave));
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

internal static class AudioPayloadReader
{
    public static byte[] ReadExactly(SafeFileHandle handle, long offset, int length)
    {
        var bytes = new byte[length];
        var totalRead = 0;
        while (totalRead < bytes.Length)
        {
            var bytesRead = RandomAccess.Read(
                handle, bytes.AsSpan(totalRead), checked(offset + totalRead));
            if (bytesRead == 0)
            {
                throw new EndOfStreamException(
                    $"Expected {bytes.Length} bytes at offset {offset}, but reached the end after {totalRead} bytes.");
            }

            totalRead += bytesRead;
        }

        return bytes;
    }
}
