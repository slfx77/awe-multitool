using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>Where a sound came from, which decides how its bytes are obtained.</summary>
public enum AudioOrigin
{
    /// <summary>A <c>Wave</c> chunk the container's directory still lists.</summary>
    LiveChunk,

    /// <summary>Carved out of a container's free space; see <see cref="OmtCarver"/>.</summary>
    Recovered,
}

/// <summary>One addressable sound. Carries no audio — reading is the caller's choice.</summary>
public sealed record AudioRef
{
    public required AudioOrigin Origin { get; init; }

    public required string SourcePath { get; init; }

    public required string Name { get; init; }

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

/// <summary>One node in a browser's source list: a container holding sounds.</summary>
public sealed record AudioSource
{
    public required string Path { get; init; }

    public required string DisplayName { get; init; }

    /// <summary>Sounds the directory lists. Never includes recovered ones.</summary>
    public required IReadOnlyList<AudioRef> Live { get; init; }

    /// <summary>Total playing time of <see cref="Live"/>.</summary>
    public TimeSpan Duration { get; init; }
}

/// <summary>Indexes every sound in an installed game, live and recoverable.</summary>
public static class AudioCatalog
{
    /// <summary>Lists every container holding sounds, without reading any audio twice.</summary>
    public static IReadOnlyList<AudioSource> Scan(
        string openedRoot, CancellationToken cancellationToken = default)
    {
        var root = GameTextureLibrary.FindInstalledRoot(openedRoot);
        var sources = new List<AudioSource>();

        foreach (var file in Directory.EnumerateFiles(root, "*.omt", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<AudioRef> live;
            try
            {
                var data = File.ReadAllBytes(file);
                if (!OmtFile.IsOmt(data))
                {
                    continue;
                }

                live = ReadLive(file, data);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                continue;
            }

            if (live.Count > 0)
            {
                sources.Add(new AudioSource
                {
                    Path = file,
                    DisplayName = System.IO.Path.GetFileName(file),
                    Live = live,
                    Duration = Total(live),
                });
            }
        }

        // By name, matching every other browser in the app.
        sources.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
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
        var bytes = new byte[item.Length];
        RandomAccess.Read(handle, bytes, item.Offset);
        return bytes;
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
