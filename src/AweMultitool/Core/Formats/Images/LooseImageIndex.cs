using System.Collections.Immutable;

namespace AweMultitool.Core.Formats.Images;

/// <summary>
///     Finds the image files an install ships beside — or instead of — its containers.
/// </summary>
/// <remarks>
///     <para>
///         <see cref="EnumerateSupportedImages" /> includes supported loose formats for image browsing
///         and export. <see cref="Enumerate" />, <see cref="ByStem" /> and <see cref="CandidatesByStem" />
///         retain the material-companion formats in <see cref="Extensions" />. Material lookup uses
///         bare texture names, so its candidate coverage and first-wins precedence remain separate.
///     </para>
///     <para>
///         Both policies share the same recursive walk: <c>&lt;root&gt;/png</c> first, the install root
///         second, then descendant directories. A material stem in <c>png/</c> therefore takes
///         precedence over the same stem at the root.
///     </para>
/// </remarks>
public static class LooseImageIndex
{
    /// <summary>
    ///     Existing material-companion extensions, lower-cased with the leading dot.
    /// </summary>
    /// <remarks>
    ///     <c>.sbg</c> and <c>.sba</c> are generation 3's own names for ordinary JPEG and Targa. The
    ///     extension is never trusted for the decode — <see cref="LooseImageFile" /> sniffs — only for
    ///     deciding what is worth opening in a tree of thousands of files.
    /// </remarks>
    public static readonly ImmutableArray<string> Extensions =
        [".png", ".tga", ".jpg", ".jpeg", ".bmp", ".dds", ".sbg", ".sba"];

    /// <summary>Image browsing and export also admit supported GIF and APNG files without changing material discovery.</summary>
    private static readonly ImmutableArray<string> SupportedImageExtensions = [.. Extensions, ".gif", ".apng"];

    /// <summary>
    ///     Directories that hold the installer rather than the game.
    /// </summary>
    /// <remarks>
    ///     Generations 3 and 4 have no <c>png/</c>, so the anchor that keeps a scan inside the installed
    ///     game for the first two generations does not fire, and opening a disc root would otherwise
    ///     walk the cabinet scratch and the redistributables.
    /// </remarks>
    private static readonly string[] SkipDirectories =
        ["AUTORUN", "DIRECTX", "_SETUP", "REDIST", "BIN", "OBJ"];

    /// <summary>Every existing material-companion image under <paramref name="root" />, in priority order.</summary>
    public static IEnumerable<string> Enumerate(
        string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Walk(root, Extensions, cancellationToken);
    }

    /// <summary>Enumerates supported loose images for the catalog and canvas export, including GIF and APNG.</summary>
    /// <param name="root">The original installed-root boundary, searched with the existing directory precedence.</param>
    /// <param name="cancellationToken">Cancels the shared directory walk and admitted file visits.</param>
    /// <returns>Distinct source paths in the same deterministic order as material discovery.</returns>
    /// <exception cref="ArgumentNullException">The root is null.</exception>
    /// <exception cref="OperationCanceledException">The caller cancels enumeration.</exception>
    /// <remarks>Only discovery coverage differs. Decoding still sniffs contents, and this method makes no
    /// assumption that a GIF or APNG contains multiple frames. Material candidate APIs retain Extensions.</remarks>
    public static IEnumerable<string> EnumerateSupportedImages(
        string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Walk(root, SupportedImageExtensions, cancellationToken);
    }

    /// <summary>Shares directory order, exclusion and duplicate handling between both discovery policies.</summary>
    /// <param name="root">The installed root.</param><param name="extensions">The exact admitted extension set.</param>
    /// <param name="cancellationToken">Cancels directory and admitted file visits.</param>
    /// <returns>Ordered unique source paths without opening image contents.</returns>
    private static IEnumerable<string> Walk(string root, ImmutableArray<string> extensions, CancellationToken cancellationToken)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pngDirectory = Path.Combine(root, "png");

        foreach (var file in InDirectory(pngDirectory, extensions, cancellationToken).Where(seen.Add))
        {
            yield return file;
        }

        foreach (var file in InDirectory(root, extensions, cancellationToken).Where(seen.Add))
        {
            yield return file;
        }

        if (!Directory.Exists(root))
        {
            yield break;
        }

        var below = Descendants(root, cancellationToken)
            .Where(directory => !string.Equals(
                directory, pngDirectory, StringComparison.OrdinalIgnoreCase));

        foreach (var directory in below)
        {
            foreach (var file in InDirectory(directory, extensions, cancellationToken).Where(seen.Add))
            {
                yield return file;
            }
        }
    }

    /// <summary>
    ///     First file per stem, case-insensitively, in <see cref="Enumerate" /> order.
    /// </summary>
    /// <remarks>
    ///     This compatibility view is sufficient for callers that deliberately use first-wins
    ///     resolution. Call <see cref="CandidatesByStem" /> when a rejected or unreadable first file
    ///     must not hide a later file with the same stem.
    /// </remarks>
    public static Dictionary<string, string> ByStem(
        string root, CancellationToken cancellationToken = default)
    {
        return CandidatesByStem(root, cancellationToken).ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value[0],
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Every file per stem, case-insensitively, retaining deterministic
    ///     <see cref="Enumerate" /> priority order.
    /// </summary>
    public static Dictionary<string, ImmutableArray<string>> CandidatesByStem(
        string root, CancellationToken cancellationToken = default)
    {
        var candidates = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Enumerate(root, cancellationToken))
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            if (!candidates.TryGetValue(stem, out var paths))
            {
                paths = [];
                candidates.Add(stem, paths);
            }

            paths.Add(file);
        }

        var index = new Dictionary<string, ImmutableArray<string>>(
            candidates.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (stem, paths) in candidates)
        {
            index.Add(stem, [.. paths]);
        }

        return index;
    }

    /// <summary>
    ///     The admitted images directly inside one directory, ordered.
    /// </summary>
    /// <remarks>
    ///     Sorted rather than left in filesystem order, because "first wins" would otherwise depend on
    ///     how the directory happens to be laid out on disk.
    /// </remarks>
    /// <param name="directory">One directory inside the existing traversal.</param>
    /// <param name="extensions">The chosen discovery policy's admitted extensions.</param>
    /// <param name="cancellationToken">Cancels each admitted file visit.</param>
    /// <returns>Sorted admitted files, or no files when the directory is unavailable.</returns>
    private static IEnumerable<string> InDirectory(string directory, ImmutableArray<string> extensions,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(directory))
        {
            yield break;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files.Where(candidate =>
                     extensions.Contains(Path.GetExtension(candidate).ToLowerInvariant())))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return file;
        }
    }

    /// <summary>Every directory below <paramref name="root" />, skipping the installer's own.</summary>
    private static IEnumerable<string> Descendants(string root, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = pending.Pop();

            string[] children;
            try
            {
                children = Directory.GetDirectories(current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            Array.Sort(children, StringComparer.OrdinalIgnoreCase);

            foreach (var child in children)
            {
                var name = Path.GetFileName(child).ToUpperInvariant();
                if (SkipDirectories.Contains(name))
                {
                    continue;
                }

                pending.Push(child);
                yield return child;
            }
        }
    }
}
