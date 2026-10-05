using AweMultitool.Core.Formats.Audio;

namespace AweMultitool.Core.Operations;

/// <summary>Plans one audio batch using AWE's loose, container and recovered output conventions.</summary>
/// <remarks>The caller supplies discovery order and owns the reader. Planning never opens sources,
/// writes output or transfers ownership. Calls are serialized, and reservations last for this batch only.</remarks>
internal sealed class AudioExportPlan
{
    private readonly AudioExportReadSession _reader;
    private readonly string _outputRoot;
    private readonly HashSet<string> _looseNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _takenContainerNames = new(StringComparer.OrdinalIgnoreCase) { "loose" };
    private readonly Dictionary<string, string> _containerNames;
    private readonly Dictionary<string, HashSet<string>> _soundNames;

    /// <summary>Starts a name-reservation scope without reading or taking ownership of the batch reader.</summary>
    /// <param name="reader">The borrowed reader retained by each returned request.</param>
    /// <param name="outputRoot">The caller's destination root, preserved without filesystem access.</param>
    /// <param name="sourcePathComparer">Source identity comparison. Null retains GUI case-insensitive grouping;
    /// CLI callers use ordinal comparison to retain distinct case-only paths on case-sensitive filesystems.</param>
    /// <exception cref="ArgumentNullException">The reader or destination is null.</exception>
    public AudioExportPlan(AudioExportReadSession reader, string outputRoot, StringComparer? sourcePathComparer = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(outputRoot);
        _reader = reader;
        _outputRoot = outputRoot;
        _containerNames = new Dictionary<string, string>(sourcePathComparer ?? StringComparer.OrdinalIgnoreCase);
        _soundNames = new Dictionary<string, HashSet<string>>(sourcePathComparer ?? StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Reserves a container folder in caller order, leaving a previous reservation unchanged.</summary>
    /// <param name="sourcePath">The original source pathname identified with the caller's chosen comparison.</param>
    /// <exception cref="ArgumentException">The pathname is null, empty or whitespace.</exception>
    /// <remarks>GUI callers can reserve all selected containers before creating requests. CLI callers reserve
    /// only containers containing sounds, so empty containers do not consume a collision suffix.</remarks>
    public void ReserveContainer(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        if (!_containerNames.ContainsKey(sourcePath))
            _containerNames.Add(sourcePath, AudioExportLayout.ContainerName(sourcePath, _takenContainerNames));
    }

    /// <summary>Releases a finished container's sound-name sets while retaining its reserved output folder.</summary>
    /// <param name="sourcePath">The finished source pathname identified with the caller's chosen comparison.</param>
    /// <exception cref="ArgumentException">The pathname is null, empty or whitespace.</exception>
    /// <remarks>CLI callers release these sets after each container to bound sound-name storage to the current
    /// source. GUI batches keep their existing cross-selection reservations by omitting this call. A later
    /// request for a released source keeps its folder but starts new live and recovered name scopes.</remarks>
    public void ReleaseContainerNames(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        _soundNames.Remove($"{sourcePath}|{(int)AudioOrigin.LiveChunk}");
        _soundNames.Remove($"{sourcePath}|{(int)AudioOrigin.Recovered}");
    }

    /// <summary>Reserves a destination for a loose sound, live chunk or recovered occurrence.</summary>
    /// <param name="reference">The captured source occurrence, preserved unchanged in the returned request.</param>
    /// <returns>A request borrowing the batch reader and carrying its independently planned destination.</returns>
    /// <exception cref="ArgumentNullException">The reference is null.</exception>
    /// <exception cref="ArgumentException">A loose occurrence lacks its root-relative source path, or a container pathname is invalid.</exception>
    /// <remarks>No sorting occurs here. Container folders are reserved on first use unless the caller reserves
    /// them earlier. Live and recovered chunks use distinct collision scopes, as do different containers.</remarks>
    public AudioExportRequest Plan(AudioRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        string directory;
        string name;
        if (reference.Origin == AudioOrigin.LooseFile)
        {
            directory = Path.Combine(_outputRoot, "loose");
            name = AudioExportLayout.LooseName(reference, _looseNames);
        }
        else
        {
            ReserveContainer(reference.SourcePath);
            directory = Path.Combine(_outputRoot, _containerNames[reference.SourcePath]);
            if (reference.Origin == AudioOrigin.Recovered)
                directory = Path.Combine(directory, "recovered");

            var scope = $"{reference.SourcePath}|{(int)reference.Origin}";
            if (!_soundNames.TryGetValue(scope, out var taken))
            {
                taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _soundNames.Add(scope, taken);
            }

            name = AudioExportLayout.SoundName(reference.Name, taken);
        }

        return new AudioExportRequest(_reader, reference, directory, name);
    }

    /// <summary>Preserves the CLI's direct loose-file output at the root without reserving batch names.</summary>
    /// <param name="reference">The direct loose source; its name is the CLI's original file stem.</param>
    /// <returns>A request retaining the original name and root; the writer still applies its normal path rules.</returns>
    /// <exception cref="ArgumentNullException">The reference is null.</exception>
    /// <exception cref="ArgumentException">The reference is not a loose file.</exception>
    /// <remarks>A direct file needs no root-relative path. This path deliberately does not sanitize or deduplicate
    /// its name during planning, preserving the existing direct-input behavior.</remarks>
    public AudioExportRequest PlanDirectLoose(AudioRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (reference.Origin != AudioOrigin.LooseFile)
            throw new ArgumentException("A direct audio input must be a loose file.", nameof(reference));
        return new AudioExportRequest(_reader, reference, _outputRoot, reference.Name);
    }
}
