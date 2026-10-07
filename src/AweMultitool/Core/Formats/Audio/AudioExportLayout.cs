using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Media;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>Shared CLI/GUI naming for original WAVE sounds and explicitly admitted loose media candidates.</summary>
internal static class AudioExportLayout
{
    /// <summary>Preserves WAVE output naming and the original extension of an explicit loose media candidate.</summary>
    /// <param name="item">The captured source occurrence; encoded candidates must be loose audio filename hints.</param>
    /// <returns>The unchanged WAVE suffix, or the original candidate suffix including its case.</returns>
    /// <exception cref="ArgumentNullException">The occurrence is null.</exception>
    /// <exception cref="ArgumentException">Its payload kind or candidate provenance is unsupported.</exception>
    public static string FileExtension(AudioRef item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.PayloadKind == AudioPayloadKind.Wave) return ".wav";
        if (item.PayloadKind != AudioPayloadKind.EncodedCandidate || item.Origin != AudioOrigin.LooseFile ||
            !AudioCandidateFormats.IsEncodedCandidatePath(item.SourcePath))
            throw new ArgumentException("An encoded audio candidate requires an eligible loose source extension.", nameof(item));
        return Path.GetExtension(item.SourcePath);
    }

    /// <summary>
    ///     Reserves a flat output directory for one OMT source. The <c>loose</c> pseudo-source is
    ///     always reserved, and repeated container stems receive deterministic suffixes rather than
    ///     sharing a directory and overwriting equal chunk names.
    /// </summary>
    public static string ContainerName(string sourcePath, HashSet<string> taken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(taken);

        // Callers seed the set with "loose", the directory used by standalone RIFF files.
        var stem = Path.GetFileNameWithoutExtension(sourcePath);
        if (string.IsNullOrWhiteSpace(stem))
        {
            stem = "container";
        }

        stem = ArchiveExtractionPath.CanonicalRelativePath(stem);

        if (taken.Add(stem))
        {
            return stem;
        }

        var fallback = stem + "-omt";
        var candidate = fallback;
        var ordinal = 2;
        while (!taken.Add(candidate))
        {
            candidate = $"{fallback}-{ordinal++}";
        }

        return candidate;
    }

    /// <summary>
    ///     Returns the extensionless path below <c>loose/</c>, preserving the source tree and retaining
    ///     both files when different source extensions collapse to the same WAVE name.
    /// </summary>
    public static string LooseName(AudioRef item, HashSet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(taken);
        if (item.Origin != AudioOrigin.LooseFile || string.IsNullOrWhiteSpace(item.RelativePath))
        {
            throw new ArgumentException("A loose sound needs a root-relative source path.", nameof(item));
        }

        var name = ArchiveExtractionPath.CanonicalRelativePath(
            Path.ChangeExtension(item.RelativePath, null) ?? item.Name);
        if (taken.Add(name))
        {
            return name;
        }

        var sourceExtension = Path.GetExtension(item.RelativePath).TrimStart('.');
        name += "-" + (sourceExtension.Length == 0
            ? "source"
            : sourceExtension.ToLowerInvariant());
        var fallback = name;
        var ordinal = 2;
        while (!taken.Add(name))
        {
            name = $"{fallback}-{ordinal++}";
        }

        return name;
    }

    /// <summary>
    ///     Returns a safe, unique extensionless name for one sound inside an output directory. OMT
    ///     metadata is untrusted and two distinct names can collapse after portable sanitisation.
    /// </summary>
    public static string SoundName(string logicalName, HashSet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(logicalName);
        ArgumentNullException.ThrowIfNull(taken);

        var name = ArchiveExtractionPath.CanonicalRelativePath(logicalName);
        if (taken.Add(name))
        {
            return name;
        }

        var parent = Path.GetDirectoryName(name.Replace('/', Path.DirectorySeparatorChar));
        var leaf = Path.GetFileName(name);
        var fallback = leaf + "-2";
        var candidate = fallback;
        var ordinal = 3;
        while (!taken.Add(string.IsNullOrEmpty(parent)
                   ? candidate
                   : Path.Combine(parent, candidate).Replace('\\', '/')))
        {
            candidate = $"{leaf}-{ordinal++}";
        }

        return string.IsNullOrEmpty(parent)
            ? candidate
            : Path.Combine(parent, candidate);
    }
}
