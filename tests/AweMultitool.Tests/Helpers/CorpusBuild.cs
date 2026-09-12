namespace AweMultitool.Tests.Helpers;

/// <summary>One staged build: the disc mirror and the installed payload beneath it.</summary>
public sealed class CorpusBuild
{
    private static readonly char[] PathSeparators = ['/', '\\'];

    internal CorpusBuild(AweGame game, string buildName, string buildDir)
    {
        Game = game;
        BuildName = buildName;
        BuildDir = buildDir;
        InstalledDir = Path.Combine(buildDir, "DATA1");
    }

    public AweGame Game { get; }

    /// <summary>The <c>Game (YYYY-M-D, Platform - Kind)</c> directory name.</summary>
    public string BuildName { get; }

    /// <summary>The disc mirror.</summary>
    public string BuildDir { get; }

    /// <summary>The extracted InstallShield payload — the game as installed.</summary>
    public string InstalledDir { get; }

    public bool Exists => Directory.Exists(InstalledDir);

    /// <summary>The scene files: <c>.scn</c>, <c>.scn3</c>, <c>.stoo</c>, <c>.sb4</c> or <c>.sb5</c>.</summary>
    public IReadOnlyList<string> SceneFiles =>
        Files("*.scn").Concat(Files("*.scn3")).Concat(Files("*.stoo"))
            .Concat(Files("*.sb4")).Concat(Files("*.sb5")).ToArray();

    /// <summary>The obfuscated script and dialogue tables.</summary>
    public IReadOnlyList<string> ScriptFiles =>
        Files("*.sb2").Concat(Files("*.sb3")).Concat(Files("*.sd2")).Concat(Files("*.sbt")).ToArray();

    /// <summary>The generation-4 entity definition files.</summary>
    public IReadOnlyList<string> DefFiles => FilesAnyCase(".def");

    /// <summary>The generation-4 script and prose text files.</summary>
    public IReadOnlyList<string> TextFiles => FilesAnyCase(".txt");

    /// <summary>The <c>Levelfile</c> directories, however each game area spells them.</summary>
    public IReadOnlyList<string> LevelfileDirs => Dirs("Levelfile");

    /// <summary>
    ///     The generation-4 level files: the extensionless, non-empty binaries inside the
    ///     <c>Levelfile</c> directories. The reader sniffs the header; this only finds the candidates.
    /// </summary>
    public IReadOnlyList<string> Levelfiles =>
        LevelfileDirs
            .SelectMany(Directory.EnumerateFiles)
            .Where(f => Path.GetExtension(f).Length == 0 && new FileInfo(f).Length > 0)
            .ToArray();

    /// <summary>The Granny 1 models — Jimmy vs Negatron and Employee of the Month.</summary>
    public IReadOnlyList<string> Grn1Files => FilesAnyCase(".grn");

    /// <summary>The Granny 2 models, in either <c>.gr2</c> or <c>.GR2</c> spelling.</summary>
    public IReadOnlyList<string> Gr2Files => FilesAnyCase(".gr2");

    /// <summary>
    ///     A directory inside the payload, matched without regard to case, or null when it is absent.
    /// </summary>
    /// <remarks>
    ///     The games disagree on capitalisation for the same directory — <c>eotm/scenes</c> against
    ///     <c>bfbb/Scenes</c>, <c>sceneart</c> against <c>Sceneart</c> — so a test that hardcodes either
    ///     spelling passes on one game and silently finds nothing on the next.
    /// </remarks>
    public string? Dir(string name)
    {
        if (!Exists)
        {
            return null;
        }

        var direct = Path.Combine(InstalledDir, name);
        if (Directory.Exists(direct))
        {
            return direct;
        }

        return Directory.EnumerateDirectories(InstalledDir)
            .FirstOrDefault(d => string.Equals(
                Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Every file under the payload matching <paramref name="pattern" />, recursively.</summary>
    public IReadOnlyList<string> Files(string pattern)
    {
        return Exists ? Directory.GetFiles(InstalledDir, pattern, SearchOption.AllDirectories) : [];
    }

    /// <summary>The scene-art container beside a scene, matched by stem, or null when absent.</summary>
    public string? SceneArtFor(string scenePath)
    {
        var art = Dir("Sceneart");
        if (art is null)
        {
            return null;
        }

        var candidate = Path.Combine(art, Path.GetFileNameWithoutExtension(scenePath) + ".omt");
        return System.IO.File.Exists(candidate) ? candidate : null;
    }

    /// <summary>
    ///     Every directory of this name anywhere under the payload, matched without regard to case.
    /// </summary>
    /// <remarks>
    ///     The plural sibling of <see cref="Dir" />, for the case where a name recurs across the tree:
    ///     Nighty Nightmare spells one <c>Levelfile</c> directory four ways across eight game areas
    ///     (<c>LEVELFILE</c>, <c>Levelfile</c>, <c>levelfile</c>, <c>LevelFILE</c>).
    /// </remarks>
    public IReadOnlyList<string> Dirs(string name)
    {
        return Exists
            ? Directory.EnumerateDirectories(InstalledDir, "*", SearchOption.AllDirectories)
                .Where(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase))
                .ToArray()
            : [];
    }

    /// <summary>
    ///     A file inside the payload matched by relative path without regard to case, or null when
    ///     absent — the sibling <see cref="Dir" /> gives to directories but file lookups lack.
    /// </summary>
    public string? File(string relativePath)
    {
        if (!Exists)
        {
            return null;
        }

        var current = InstalledDir;
        var segments = relativePath.Split(PathSeparators);
        for (var i = 0; i < segments.Length; i++)
        {
            var last = i == segments.Length - 1;
            var entries = last
                ? Directory.EnumerateFileSystemEntries(current)
                : Directory.EnumerateDirectories(current);
            var match = entries.FirstOrDefault(e => string.Equals(
                Path.GetFileName(e), segments[i], StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                return null;
            }

            current = match;
        }

        return System.IO.File.Exists(current) ? current : null;
    }

    /// <summary>
    ///     Every file under the payload whose extension matches one of <paramref name="extensions" />
    ///     (each given with its leading dot), compared without regard to case.
    /// </summary>
    /// <remarks>
    ///     <see cref="Files" /> defers to <c>Directory.GetFiles</c>, whose pattern folds case on Windows
    ///     but not on Linux — and Nighty Nightmare ships both <c>.GR2</c> and <c>.gr2</c>. This compares
    ///     the extension itself, so a corpus gate holds on either operating system.
    /// </remarks>
    public IReadOnlyList<string> FilesAnyCase(params string[] extensions)
    {
        if (!Exists)
        {
            return [];
        }

        var wanted = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
        return Directory.EnumerateFiles(InstalledDir, "*", SearchOption.AllDirectories)
            .Where(f => wanted.Contains(Path.GetExtension(f)))
            .ToArray();
    }

    /// <summary>
    ///     The texture container beside a model, matched by stem — Employee of the Month ships one
    ///     <c>.omt</c> per <c>.grn</c>. Null when the game resolves textures from loose images instead.
    /// </summary>
    public static string? ModelTexturesFor(string modelPath)
    {
        var directory = Path.GetDirectoryName(modelPath);
        if (directory is null || !Directory.Exists(directory))
        {
            return null;
        }

        var wanted = Path.GetFileNameWithoutExtension(modelPath) + ".omt";
        return Directory.EnumerateFiles(directory)
            .FirstOrDefault(f => string.Equals(
                Path.GetFileName(f), wanted, StringComparison.OrdinalIgnoreCase));
    }
}