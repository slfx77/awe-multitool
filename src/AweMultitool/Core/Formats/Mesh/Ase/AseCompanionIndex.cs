using System.Globalization;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>
///     Finds the textured base mesh that an animation file borrows its surface from.
/// </summary>
/// <remarks>
///     <para>
///         The game splits a character across many <c>.ASE</c> files, and only one of them is complete.
///         <c>bennystop.ASE</c> carries texture coordinates and a material; <c>bennywalk</c>,
///         <c>bennytalk</c> and the rest carry nothing but vertex positions. They are not separate models —
///         every file for one character shares an exact vertex and face count, so the engine plays them
///         against the base mesh's surface.
///     </para>
///     <para>
///         108 of the 116 texture-less files in the corpus match a textured sibling this way. Without the
///         pairing they render as untextured white, which is what they literally contain.
///     </para>
/// </remarks>
/// <param name="directory">The source directory whose unique ASE siblings may supply surfaces.</param>
/// <param name="classes">Optional engine membership table; defaults to the shipped binding table.</param>
/// <param name="content">Optional exact-read identity owner; use one fresh index per preparation.</param>
public sealed class AseCompanionIndex(string directory, AseClassTable? classes = null, SourceReadFingerprint? content = null)
{
    /// <summary>How much of a filename two files must share before they can be one character.</summary>
    private const int MinimumSharedPrefix = 3;

    /// <summary>
    ///     How much of a filename a loose file must share with a class member before an exact topology
    ///     match is taken as proof they are the same character.
    /// </summary>
    /// <remarks>
    ///     Five is where the corpus separates. At five the rule adopts nine files and every one is
    ///     right; at four it starts claiming <c>waterlevel4</c> for the hydrant and every <c>door*</c>
    ///     for the one door the table happens to name, because a door and a water plane are both boxes
    ///     and topology alone cannot tell them apart.
    /// </remarks>
    private const int ConfirmedSharedPrefix = 5;

    private readonly AseClassTable _classes = classes ?? AseClassTable.Default;

    private readonly Dictionary<string, AseScene> _parsed = new(StringComparer.Ordinal);
    private List<(string File, List<(int, int)> Topology)>? _donors;
    private List<FileEntry>? _files;
    private string[]? _paths;
    private Dictionary<string, string>? _pathsByName;

    /// <summary>
    ///     Groups the directory into characters.
    /// </summary>
    /// <exception cref="InvalidDataException">Sibling filenames collide under the game's case-insensitive lookup.</exception>
    /// <remarks>
    ///     <para>
    ///         A file with its own texture coordinates is a model in its own right; a file without them is
    ///         an animation, and belongs to whichever textured file it matches. Grouping on topology alone
    ///         would be wrong — every door in the game is an eight-vertex box, and they are twelve separate
    ///         props rather than twelve poses of one.
    ///     </para>
    ///     <para>
    ///         The character's name is the prefix its files share: <c>bennystop</c> plus <c>bennywalk</c>
    ///         and <c>bennytalk</c> gives "benny".
    ///     </para>
    /// </remarks>
    public IReadOnlyList<AseCharacter> GroupCharacters()
    {
        var files = IndexFiles();
        var grouped = new HashSet<string>(StringComparer.Ordinal);
        var claimed = new List<(string ClassName, List<FileEntry> Owned)>();

        // The engine's own grouping, where it has one. This is the only source that knows
        // cindwave belongs to Cindy despite being a different mesh from cindstop, or that the
        // twelve identical door boxes are twelve different props.
        foreach (var (className, rows) in _classes.ByClass)
        {
            var owned = rows
                .Select(row => files.FirstOrDefault(f =>
                    string.Equals(Path.GetFileName(f.File), row.Ase, StringComparison.OrdinalIgnoreCase)))
                .Where(f => f is not null)
                .Select(f => f!)
                .ToList();

            if (owned.Count == 0)
            {
                continue;
            }

            foreach (var f in owned)
            {
                grouped.Add(f.File);
            }

            claimed.Add((className, owned));
        }

        // The table only names the files the executable loads, and 79 meshes on the disc are
        // named nowhere in it. Adoption runs after every class has taken its own rows, so a file
        // the table does name can never be pulled into someone else's character.
        var leftover = files.Where(f => !grouped.Contains(f.File)).ToList();
        var characters = new List<AseCharacter>();
        foreach (var (className, owned) in claimed)
        {
            Adopt(owned, NameOf(className, owned), leftover, grouped);
            characters.Add(BuildCharacter(className, owned));
        }

        // Whatever is still loose groups among itself on filename and topology.
        characters.AddRange(GroupUnclaimed([.. leftover.Where(f => !grouped.Contains(f.File))]));

        return [.. characters.OrderBy(static c => c.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Moves the loose files that belong to a class out of <paramref name="leftover" />.</summary>
    private static void Adopt(
        List<FileEntry> owned, string name, List<FileEntry> leftover, HashSet<string> grouped)
    {
        // Snapshot, so one adoption cannot become the evidence for the next and walk a class along
        // a chain of near-names.
        var members = owned.ToList();
        var adopted = leftover
            .Where(f => !grouped.Contains(f.File) && BelongsTo(f, members, name))
            .ToList();

        foreach (var file in adopted)
        {
            grouped.Add(file.File);
            owned.Add(file);
        }
    }

    /// <summary>
    ///     Whether a file the class table never names belongs to a class anyway.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Two rules, and a file needs only one. A surface-less file extending the character's shared
    ///         name is an animation the table missed — <c>godbark</c> and <c>goddead</c> belong to Goddard,
    ///         <c>libywave</c> to Libby. Requiring no surface is what stops a prop like <c>doorgrill</c>
    ///         being swallowed by a character called "door".
    ///     </para>
    ///     <para>
    ///         The second rule compares against the class's individual files rather than the name they
    ///         collapse to, because that name is often too specific to match anything: Hugh's two files
    ///         share <c>abductst</c>, which <c>abductwave</c> does not extend even though it is the same
    ///         72-vertex mesh. Here an exact topology match carries the proof, so a surface of its own is
    ///         no longer disqualifying — which is how <c>plantstop</c>, the one textured pose of a
    ///         character whose other three poses are bare, finally reaches its own animations.
    ///     </para>
    /// </remarks>
    private static bool BelongsTo(FileEntry file, List<FileEntry> owned, string name)
    {
        return (!file.HasSurface && name.Length >= MinimumSharedPrefix &&
                file.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)) ||
               owned.Exists(o => CommonPrefixLength(file.Name, o.Name) >= ConfirmedSharedPrefix &&
                                 SignaturesMatch(file.Topology, o.Topology));
    }

    /// <summary>
    ///     Splits a class into the file that carries its surface and the poses that play against it.
    /// </summary>
    /// <remarks>
    ///     The base is the textured member; a class with none still groups, it just has no surface to
    ///     lend. Where several are textured, the shortest name is the rest pose.
    /// </remarks>
    private static (FileEntry Base, List<string> Clips) SplitBase(List<FileEntry> owned)
    {
        var baseFile = owned
            .OrderByDescending(f => f.HasSurface)
            .ThenBy(f => f.Name.Length)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .First();

        var clips = owned
            .Where(f => f != baseFile)
            .Select(f => f.File)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return (baseFile, clips);
    }

    private static AseCharacter BuildCharacter(string className, List<FileEntry> owned)
    {
        var (baseFile, clips) = SplitBase(owned);

        return new AseCharacter(DisplayName(className, baseFile, clips), baseFile.File, clips, className);
    }

    private static string NameOf(string className, List<FileEntry> owned)
    {
        var (baseFile, clips) = SplitBase(owned);

        return DisplayName(className, baseFile, clips);
    }

    /// <summary>
    ///     A readable name for a class: the prefix its files share, falling back to the class name with
    ///     the engine's <c>C3D</c> prefix removed.
    /// </summary>
    private static string DisplayName(string className, FileEntry baseFile, List<string> clips)
    {
        var shared = NameFor(baseFile, clips);
        if (clips.Count > 0 && shared.Length >= 3 && !shared.Equals(baseFile.Name, StringComparison.Ordinal))
        {
            return shared;
        }

        var trimmed = className.StartsWith("C3D", StringComparison.Ordinal) ? className[3..] : className;
        return trimmed.Length > 0 ? trimmed : baseFile.Name;
    }

    /// <summary>
    ///     Groups the files no class claims, by shared filename prefix confirmed by topology.
    /// </summary>
    /// <remarks>
    ///     Name first, topology second — the reverse of what it used to be. Topology alone cannot tell
    ///     a character's second mesh from an unrelated prop of the same size, and it splits a character
    ///     whose animation happens to have a different vertex count.
    /// </remarks>
    private static List<AseCharacter> GroupUnclaimed(List<FileEntry> files)
    {
        var characters = new List<AseCharacter>();
        var used = new HashSet<string>(StringComparer.Ordinal);

        foreach (var baseFile in files
                     .Where(static f => f.HasSurface)
                     .OrderBy(static f => f.Name.Length)
                     .ThenBy(static f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!used.Add(baseFile.File))
            {
                continue;
            }

            var clips = new List<string>();
            foreach (var candidate in files)
            {
                if (candidate.HasSurface || used.Contains(candidate.File) ||
                    CommonPrefixLength(baseFile.Name, candidate.Name) < MinimumSharedPrefix ||
                    !SignaturesMatch(baseFile.Topology, candidate.Topology))
                {
                    continue;
                }

                used.Add(candidate.File);
                clips.Add(candidate.File);
            }

            clips.Sort(StringComparer.OrdinalIgnoreCase);
            characters.Add(new AseCharacter(NameFor(baseFile, clips), baseFile.File, clips));
        }

        foreach (var orphan in files.Where(f => !used.Contains(f.File)))
        {
            characters.Add(new AseCharacter(orphan.Name, orphan.File, []));
        }

        return characters;
    }

    private static string NameFor(FileEntry baseFile, List<string> clips)
    {
        if (clips.Count == 0)
        {
            return baseFile.Name;
        }

        var prefix = baseFile.Name;
        foreach (var clip in clips)
        {
            var length = CommonPrefixLength(prefix, Path.GetFileNameWithoutExtension(clip));
            prefix = prefix[..length];
        }

        return prefix.Length >= 3 ? prefix : baseFile.Name;
    }

    private static int CommonPrefixLength(string a, string b)
    {
        var length = 0;
        while (length < a.Length && length < b.Length &&
               char.ToLowerInvariant(a[length]) == char.ToLowerInvariant(b[length]))
        {
            length++;
        }

        return length;
    }

    private static bool SignaturesMatch(List<(int, int)> a, List<(int, int)> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Captures exact sibling paths after validating that case-insensitive companion names are unique.</summary>
    /// <returns>The cached path snapshot; file contents are read only when topology is needed.</returns>
    /// <exception cref="InvalidDataException">Several sibling filenames differ only by case.</exception>
    private string[] IndexPaths()
    {
        if (_paths is not null)
        {
            return _paths;
        }

        if (!Directory.Exists(directory))
        {
            return _paths = [];
        }

        var paths = AseFileDiscovery.FindFiles(directory);
        AseFileDiscovery.RequireUniqueCompanionNames(paths);
        return _paths = paths;
    }

    /// <summary>Resolves a caller's filename casing to its unique admitted sibling without changing physical source identity.</summary>
    /// <param name="sourcePath">An exact or case-aliased path in this index's directory.</param>
    /// <returns>The admitted absolute path, or the caller's absolute path when no sibling name matches.</returns>
    /// <exception cref="InvalidDataException">Several sibling filenames differ only by case.</exception>
    internal string ResolveSourcePath(string sourcePath)
    {
        var paths = IndexPaths();
        var absolutePath = Path.GetFullPath(sourcePath);
        var directoryComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!string.Equals(Path.GetDirectoryName(absolutePath),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)), directoryComparison))
        {
            return absolutePath;
        }

        _pathsByName ??= paths.ToDictionary(static path => Path.GetFileName(path),
            static path => path, StringComparer.OrdinalIgnoreCase);
        return _pathsByName.GetValueOrDefault(Path.GetFileName(absolutePath), absolutePath);
    }

    /// <summary>Scans each admitted sibling once for topology and surface presence, ignoring unreadable files.</summary>
    /// <returns>The cached content index, published only after complete name admission and scanning.</returns>
    private List<FileEntry> IndexFiles()
    {
        if (_files is not null)
        {
            return _files;
        }

        var files = new List<FileEntry>();
        foreach (var file in IndexPaths())
        {
            try
            {
                var text = SourceFileRead.ReadAllText(file, content);
                var signature = ScanSignature(text);
                if (signature.Count > 0)
                {
                    files.Add(new FileEntry(
                        file,
                        Path.GetFileNameWithoutExtension(file),
                        text.Contains("*MESH_TVERT ", StringComparison.Ordinal),
                        signature));
                }
            }
            catch (IOException)
            {
                // An unreadable file simply does not appear.
            }
        }

        return _files = files;
    }

    /// <summary>
    ///     Returns the textured scene whose topology matches, or <see langword="null" /> when the file
    ///     already has its own surface or nothing matches.
    /// </summary>
    /// <exception cref="InvalidDataException">Sibling filenames collide under the game's case-insensitive lookup.</exception>
    public AseScene? FindDonor(AseScene scene, string scenePath)
    {
        ArgumentNullException.ThrowIfNull(scene);
        scenePath = ResolveSourcePath(scenePath);

        if (scene.Objects.Any(static o => o.Frames.Count > 0 && o.Frames[0].TexCoords.Length > 0))
        {
            return null;
        }

        var wanted = Signature(scene);
        if (wanted.Count == 0)
        {
            return null;
        }

        _donors ??= [.. IndexFiles().Where(static f => f.HasSurface).Select(static f => (f.File, f.Topology))];

        var wantedClass = _classes.ClassFor(scenePath);
        var sceneName = Path.GetFileNameWithoutExtension(scenePath);

        // Rank rather than take the first match. Several characters share a vertex count with an
        // unrelated prop, and alphabetical order gave sparrow2 a fish's texture coordinates.
        var best = _donors
            .Where(d => !string.Equals(d.File, scenePath, StringComparison.Ordinal) &&
                        SignaturesMatch(d.Topology, wanted))
            .OrderByDescending(d => wantedClass is not null &&
                                    string.Equals(_classes.ClassFor(d.File), wantedClass, StringComparison.Ordinal))
            .ThenByDescending(d => CommonPrefixLength(Path.GetFileNameWithoutExtension(d.File), sceneName))
            .ThenBy(d => d.File, StringComparer.OrdinalIgnoreCase)
            .Select(d => (string?)d.File)
            .FirstOrDefault();

        return best is null ? null : Parse(best);
    }

    private static List<(int, int)> Signature(AseScene scene)
    {
        return
        [
            .. scene.Objects
                .Where(static o => o.Frames.Count > 0)
                .Select(static o => (o.Frames[0].Vertices.Length, o.Frames[0].Faces.Length))
        ];
    }

    /// <summary>Parses an exact admitted source path once, retaining its physical basename and absolute URI.</summary>
    /// <param name="path">The original absolute donor path from the directory snapshot.</param>
    /// <returns>The cached parsed donor scene owned by this index.</returns>
    private AseScene Parse(string path)
    {
        if (_parsed.TryGetValue(path, out var cached))
        {
            return cached;
        }

        var scene = AseParser.ParseFile(path, content);
        _parsed[path] = scene;
        return scene;
    }

    /// <summary>
    ///     Extracts one <c>(vertices, faces)</c> pair per geometry object, ignoring repeats from the
    ///     animation frames that follow.
    /// </summary>
    private static List<(int, int)> ScanSignature(string text)
    {
        var signature = new List<(int, int)>();
        var position = 0;

        while (true)
        {
            var objectStart = text.IndexOf("*GEOMOBJECT", position, StringComparison.Ordinal);
            if (objectStart < 0)
            {
                break;
            }

            var next = text.IndexOf("*GEOMOBJECT", objectStart + 1, StringComparison.Ordinal);
            var end = next < 0 ? text.Length : next;
            position = objectStart + 1;

            var vertices = ReadFirstCount(text, "*MESH_NUMVERTEX ", objectStart, end);
            var faces = ReadFirstCount(text, "*MESH_NUMFACES ", objectStart, end);
            if (vertices >= 0 && faces >= 0)
            {
                signature.Add((vertices, faces));
            }
        }

        return signature;
    }

    private static int ReadFirstCount(string text, string tag, int start, int end)
    {
        var at = text.IndexOf(tag, start, end - start, StringComparison.Ordinal);
        if (at < 0)
        {
            return -1;
        }

        at += tag.Length;
        var stop = at;
        while (stop < end && char.IsAsciiDigit(text[stop]))
        {
            stop++;
        }

        return int.TryParse(text.AsSpan(at, stop - at), NumberStyles.Integer, CultureInfo.InvariantCulture,
            out var value)
            ? value
            : -1;
    }

    private sealed record FileEntry(string File, string Name, bool HasSurface, List<(int, int)> Topology);

    /// <summary>
    ///     One character: the file holding its surface, plus the animations that play against it.
    /// </summary>
    /// <param name="ClassName">
    ///     The engine class that owns the group, or <see langword="null" /> when the class table names
    ///     none of its files. Carried on the group rather than looked up from
    ///     <see cref="BasePath" />, because the base may be a file the table never named — the disc
    ///     holds Girl Eating Plant's only textured pose, and the executable loads the other three.
    /// </param>
    public sealed record AseCharacter(
        string Name,
        string BasePath,
        IReadOnlyList<string> AnimationPaths,
        string? ClassName = null);
}
