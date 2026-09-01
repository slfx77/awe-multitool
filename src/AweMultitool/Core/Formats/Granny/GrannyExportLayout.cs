using System.Globalization;
using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>One source file and the collision-safe relative identity shared by all of its exports.</summary>
public sealed record GrannyExportPlan(string SourcePath, string RelativeSourcePath);

/// <summary>Safe, stable output paths for Granny models and their embedded textures.</summary>
/// <remarks>
/// The API takes a source path relative to the opened model root rather than an artist-authored
/// texture path. This preserves the install tree, prevents same-stem models from overwriting one
/// another, and never recreates the absolute workstation paths stored in Granny metadata. Batch
/// exporters should obtain those identities through <see cref="PlanSources"/>.
/// </remarks>
public static class GrannyExportLayout
{
    /// <summary>
    /// Assigns deterministic root-relative identities to a batch of model sources. Unique sources
    /// keep their original path. When two files would share one extensionless destination, the
    /// later source gains an extension suffix and, only if necessary, a numeric suffix.
    /// </summary>
    public static IReadOnlyList<GrannyExportPlan> PlanSources(
        IEnumerable<string> sourcePaths,
        string? inputRoot)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        var candidates = sourcePaths
            .Select(sourcePath => new GrannyExportPlan(
                sourcePath, RelativeSourcePath(sourcePath, inputRoot)))
            .ToList();
        candidates.Sort(static (left, right) =>
        {
            var relative = ComparePortablePaths(
                left.RelativeSourcePath, right.RelativeSourcePath);
            return relative != 0
                ? relative
                : ComparePortablePaths(left.SourcePath, right.SourcePath);
        });

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plans = new List<GrannyExportPlan>(candidates.Count);
        foreach (var candidate in candidates)
        {
            plans.Add(candidate with
            {
                RelativeSourcePath = ReserveIdentity(candidate.RelativeSourcePath, used),
            });
        }

        return plans;
    }

    /// <summary>
    /// Returns a model file's identity relative to a directory input, or its bare filename for a
    /// single-file input.
    /// </summary>
    public static string RelativeSourcePath(string sourcePath, string? inputRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        if (inputRoot is null)
        {
            var fileName = Path.GetFileName(sourcePath);
            ValidateRelativeSource(fileName);
            return fileName;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(inputRoot);
        var relative = Path.GetRelativePath(
            Path.GetFullPath(inputRoot), Path.GetFullPath(sourcePath));
        ValidateRelativeSource(relative);
        return relative;
    }

    /// <summary>The GLB path for one planned root-relative Granny source identity.</summary>
    public static string ModelPath(string outputRoot, string relativeSourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRoot);
        ValidateRelativeSource(relativeSourcePath);
        var relativeOutput = Path.ChangeExtension(relativeSourcePath, ".glb") ??
            throw new InvalidDataException("The Granny source has no usable filename.");
        return ArchiveExtractionPath.Resolve(outputRoot, relativeOutput);
    }

    /// <summary>
    /// The PNG path for one planned source: model parent, model stem, ordinal, then texture stem.
    /// </summary>
    public static string TexturePath(
        string textureRoot,
        string relativeSourcePath,
        int ordinal,
        string? textureSourceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(textureRoot);
        ValidateRelativeSource(relativeSourcePath);
        if (ordinal <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinal), "Texture ordinals are one-based.");
        }

        var parent = Path.GetDirectoryName(relativeSourcePath);
        var modelStem = Path.GetFileNameWithoutExtension(relativeSourcePath);
        if (string.IsNullOrWhiteSpace(modelStem))
        {
            throw new InvalidDataException("The Granny source has no usable filename.");
        }

        // SourceStem understands the Windows paths stored in the files even on Unix hosts. Only
        // this leaf is retained; drive letters, UNC roots and artist directories are discarded.
        var textureStem = string.IsNullOrWhiteSpace(textureSourceName)
            ? "texture"
            : GrannyTextureLibrary.SourceStem(textureSourceName);
        if (string.IsNullOrWhiteSpace(textureStem))
        {
            textureStem = "texture";
        }

        textureStem = SanitisePortableStem(textureStem);

        var fileName = ordinal.ToString(CultureInfo.InvariantCulture) + "-" + textureStem + ".png";
        var relativeOutput = string.IsNullOrEmpty(parent)
            ? Path.Combine(modelStem, fileName)
            : Path.Combine(parent, modelStem, fileName);
        return ArchiveExtractionPath.Resolve(textureRoot, relativeOutput);
    }

    private static string ReserveIdentity(string relativeSourcePath, HashSet<string> used)
    {
        if (used.Add(DestinationIdentity(relativeSourcePath)))
        {
            return relativeSourcePath;
        }

        var parent = Path.GetDirectoryName(relativeSourcePath);
        var stem = Path.GetFileNameWithoutExtension(relativeSourcePath);
        var extension = Path.GetExtension(relativeSourcePath);
        var extensionSuffix = extension.TrimStart('.').ToLowerInvariant();
        extensionSuffix = extensionSuffix.Length == 0
            ? "granny"
            : SanitisePortableStem(extensionSuffix);

        for (var ordinal = 1; ordinal < int.MaxValue; ordinal++)
        {
            var suffix = ordinal == 1
                ? $"-{extensionSuffix}"
                : $"-{extensionSuffix}-{ordinal}";
            var fileName = stem + suffix + extension;
            var candidate = string.IsNullOrEmpty(parent)
                ? fileName
                : Path.Combine(parent, fileName);
            if (used.Add(DestinationIdentity(candidate)))
            {
                return candidate;
            }
        }

        throw new InvalidDataException(
            $"No unique export identity is available for '{relativeSourcePath}'.");
    }

    private static string DestinationIdentity(string relativeSourcePath)
    {
        var modelPath = Path.ChangeExtension(relativeSourcePath, ".glb") ?? relativeSourcePath;
        return ArchiveExtractionPath.CanonicalRelativePath(modelPath);
    }

    private static int ComparePortablePaths(string left, string right)
    {
        var normalLeft = left.Replace('\\', '/');
        var normalRight = right.Replace('\\', '/');
        var insensitive = StringComparer.OrdinalIgnoreCase.Compare(normalLeft, normalRight);
        return insensitive != 0
            ? insensitive
            : StringComparer.Ordinal.Compare(normalLeft, normalRight);
    }

    private static string SanitisePortableStem(string value)
    {
        // Path.GetInvalidFileNameChars follows the host, but exported trees are commonly moved
        // between hosts. Apply the Windows superset here so artist-authored metadata produces the
        // same safe leaf everywhere; ArchiveExtractionPath still handles device names afterward.
        const string invalid = "<>:\"/\\|?*";
        var cleaned = new string(value.Select(character =>
                character < ' ' || invalid.Contains(character) ? '_' : character)
            .ToArray())
            .TrimEnd(' ', '.');
        return cleaned is "" or "." or ".." ? "texture" : cleaned;
    }

    private static void ValidateRelativeSource(string relativeSourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativeSourcePath);

        // Path.IsPathRooted follows the host. Also reject Windows drive/UNC notation explicitly so
        // the same adversarial input is refused by Linux and macOS builds.
        var windowsDrive = relativeSourcePath.Length >= 2 &&
            char.IsAsciiLetter(relativeSourcePath[0]) && relativeSourcePath[1] == ':';
        if (Path.IsPathRooted(relativeSourcePath) || windowsDrive ||
            relativeSourcePath.StartsWith('\\') || relativeSourcePath.StartsWith('/'))
        {
            throw new InvalidDataException(
                $"Granny source path '{relativeSourcePath}' must be relative to the opened root.");
        }

        var segments = relativeSourcePath.Replace('\\', '/').Split('/');
        if (segments.Any(static segment => segment is "" or "." or ".."))
        {
            throw new InvalidDataException(
                $"Granny source path '{relativeSourcePath}' is not a canonical relative path.");
        }
    }
}
