using Xunit;

[assembly: AssemblyFixture(typeof(AweMultitool.Tests.Helpers.TestPaths))]

namespace AweMultitool.Tests.Helpers;

/// <summary>The AWE Games PC titles the corpus can hold.</summary>
public enum AweGame
{
    /// <summary>Generation 1 — real-time 3D. The game this repository started from.</summary>
    JimmyNeutron,

    /// <summary>Generation 1 — the same engine, one year on.</summary>
    JimmyVsNegatron,

    /// <summary>Generation 2 — pre-rendered isometric, the first to use <c>RMAC</c> scenes.</summary>
    EmployeeOfTheMonth,

    /// <summary>Generation 2.</summary>
    BattleForBikiniBottom,

    /// <summary>Generation 2, and the last game to ship an OMT container.</summary>
    ScoobyDoo2,

    /// <summary>Generation 3 — the container is gone and every asset is a loose file.</summary>
    Movie,

    /// <summary>Generation 3.</summary>
    LightsCameraPants,

    /// <summary>Generation 4 — almost everything is plain text.</summary>
    NightyNightmare,

    /// <summary>A different engine entirely, kept for completeness. Nothing here reads it.</summary>
    OperationKrabbyPatty,
}

/// <summary>One staged build: the disc mirror and the installed payload beneath it.</summary>
public sealed class CorpusBuild
{
    internal CorpusBuild(AweGame game, string buildName, string buildDir)
    {
        Game = game;
        BuildName = buildName;
        BuildDir = buildDir;
        InstalledDir = Path.Combine(buildDir, "DATA1");
    }

    private static readonly char[] PathSeparators = ['/', '\\'];

    public AweGame Game { get; }

    /// <summary>The <c>Game (YYYY-M-D, Platform - Kind)</c> directory name.</summary>
    public string BuildName { get; }

    /// <summary>The disc mirror.</summary>
    public string BuildDir { get; }

    /// <summary>The extracted InstallShield payload — the game as installed.</summary>
    public string InstalledDir { get; }

    public bool Exists => Directory.Exists(InstalledDir);

    /// <summary>
    /// A directory inside the payload, matched without regard to case, or null when it is absent.
    /// </summary>
    /// <remarks>
    /// The games disagree on capitalisation for the same directory — <c>eotm/scenes</c> against
    /// <c>bfbb/Scenes</c>, <c>sceneart</c> against <c>Sceneart</c> — so a test that hardcodes either
    /// spelling passes on one game and silently finds nothing on the next.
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

    /// <summary>Every file under the payload matching <paramref name="pattern"/>, recursively.</summary>
    public IReadOnlyList<string> Files(string pattern) =>
        Exists ? Directory.GetFiles(InstalledDir, pattern, SearchOption.AllDirectories) : [];

    /// <summary>The scene files: <c>.scn</c>, <c>.scn3</c>, <c>.stoo</c>, <c>.sb4</c> or <c>.sb5</c>.</summary>
    public IReadOnlyList<string> SceneFiles =>
        Files("*.scn").Concat(Files("*.scn3")).Concat(Files("*.stoo"))
            .Concat(Files("*.sb4")).Concat(Files("*.sb5")).ToArray();

    /// <summary>The obfuscated script and dialogue tables.</summary>
    public IReadOnlyList<string> ScriptFiles =>
        Files("*.sb2").Concat(Files("*.sb3")).Concat(Files("*.sd2")).Concat(Files("*.sbt")).ToArray();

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
    /// Every directory of this name anywhere under the payload, matched without regard to case.
    /// </summary>
    /// <remarks>
    /// The plural sibling of <see cref="Dir"/>, for the case where a name recurs across the tree:
    /// Nighty Nightmare spells one <c>Levelfile</c> directory four ways across eight game areas
    /// (<c>LEVELFILE</c>, <c>Levelfile</c>, <c>levelfile</c>, <c>LevelFILE</c>).
    /// </remarks>
    public IReadOnlyList<string> Dirs(string name) =>
        Exists
            ? Directory.EnumerateDirectories(InstalledDir, "*", SearchOption.AllDirectories)
                .Where(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase))
                .ToArray()
            : [];

    /// <summary>
    /// A file inside the payload matched by relative path without regard to case, or null when
    /// absent — the sibling <see cref="Dir"/> gives to directories but file lookups lack.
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
    /// Every file under the payload whose extension matches one of <paramref name="extensions"/>
    /// (each given with its leading dot), compared without regard to case.
    /// </summary>
    /// <remarks>
    /// <see cref="Files"/> defers to <c>Directory.GetFiles</c>, whose pattern folds case on Windows
    /// but not on Linux — and Nighty Nightmare ships both <c>.GR2</c> and <c>.gr2</c>. This compares
    /// the extension itself, so a corpus gate holds on either operating system.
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

    /// <summary>The generation-4 entity definition files.</summary>
    public IReadOnlyList<string> DefFiles => FilesAnyCase(".def");

    /// <summary>The generation-4 script and prose text files.</summary>
    public IReadOnlyList<string> TextFiles => FilesAnyCase(".txt");

    /// <summary>The <c>Levelfile</c> directories, however each game area spells them.</summary>
    public IReadOnlyList<string> LevelfileDirs => Dirs("Levelfile");

    /// <summary>
    /// The generation-4 level files: the extensionless, non-empty binaries inside the
    /// <c>Levelfile</c> directories. The reader sniffs the header; this only finds the candidates.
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
    /// The texture container beside a model, matched by stem — Employee of the Month ships one
    /// <c>.omt</c> per <c>.grn</c>. Null when the game resolves textures from loose images instead.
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

/// <summary>
/// Locates the gitignored game-data corpus. Tests that need it skip when it is absent, so a clone
/// without <c>Sample/</c> still runs green.
/// </summary>
public sealed class TestPaths
{
    /// <summary>Corpus build directory name, following <c>Game (YYYY-M-D, Platform - Kind)</c>.</summary>
    public const string BuildName = "Jimmy Neutron Boy Genius (2001-10-1, PC - Final)";

    /// <summary>
    /// Every build the corpus can hold, by the directory name it is staged under.
    /// </summary>
    /// <remarks>
    /// Dates are the disc's primary volume descriptor, except for the three re-presses whose
    /// <c>DATA1.CAB</c> predates it by more than a year: <i>The SpongeBob SquarePants Movie</i>
    /// (mastered 2006-05-24, built 2004-09-03), <i>Nighty Nightmare</i> (2007-05-08 / 2006-07-13)
    /// and <i>Operation Krabby Patty</i> (2003-03-10 / 2001-09-14). Those carry the build date, as
    /// the SampleGenerator convention does for any disc whose master date misstates the build.
    /// </remarks>
    private static readonly (AweGame Game, string Name)[] KnownBuilds =
    [
        (AweGame.JimmyNeutron, BuildName),
        (AweGame.JimmyVsNegatron,
            "The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)"),
        (AweGame.EmployeeOfTheMonth,
            "SpongeBob SquarePants Employee of the Month (2002-9-3, PC - Final)"),
        (AweGame.BattleForBikiniBottom,
            "SpongeBob SquarePants Battle for Bikini Bottom (2003-9-16, PC - Final)"),
        (AweGame.ScoobyDoo2, "Scooby-Doo 2 Monsters Unleashed (2004-2-23, PC - Final)"),
        (AweGame.Movie, "The SpongeBob SquarePants Movie (2004-9-3, PC - Final)"),
        (AweGame.LightsCameraPants,
            "SpongeBob SquarePants Lights Camera Pants (2005-9-16, PC - Final)"),
        (AweGame.NightyNightmare,
            "SpongeBob SquarePants Nighty Nightmare (2006-7-13, PC - Final)"),
        (AweGame.OperationKrabbyPatty,
            "SpongeBob SquarePants Operation Krabby Patty (2001-9-14, PC - Final)"),
    ];

    private readonly Dictionary<AweGame, CorpusBuild> _builds = [];

    public TestPaths()
    {
        RepoRoot = FindUpwards("AweMultitool.slnx");
        SampleBuildsDir = RepoRoot is null ? null : Path.Combine(RepoRoot, "Sample", "Builds");
        BuildDir = SampleBuildsDir is null ? null : Path.Combine(SampleBuildsDir, BuildName);
        InstalledDir = BuildDir is null ? null : Path.Combine(BuildDir, "DATA1");

        if (SampleBuildsDir is null)
        {
            return;
        }

        foreach (var (game, name) in KnownBuilds)
        {
            _builds[game] = new CorpusBuild(game, name, Path.Combine(SampleBuildsDir, name));
        }
    }

    public string? RepoRoot { get; }

    public string? SampleBuildsDir { get; }

    public string? BuildDir { get; }

    /// <summary>The extracted InstallShield payload — the game as installed.</summary>
    public string? InstalledDir { get; }

    public string? OmtDir => Combine(InstalledDir, "omt");

    public string? AseDir => Combine(InstalledDir, "ASE");

    public string? PngDir => Combine(InstalledDir, "png");

    public string? GamDir => Combine(InstalledDir, "gam");

    public bool HasCorpus => InstalledDir is not null && Directory.Exists(InstalledDir);

    /// <summary>Every build that is actually staged.</summary>
    public IReadOnlyList<CorpusBuild> Builds =>
        _builds.Values.Where(b => b.Exists).OrderBy(b => b.Game).ToArray();

    /// <summary>The staged build for one game, or null when it is absent.</summary>
    public CorpusBuild? Build(AweGame game) =>
        _builds.TryGetValue(game, out var build) && build.Exists ? build : null;

    /// <summary>Whether one game is staged.</summary>
    public bool Has(AweGame game) => Build(game) is not null;

    /// <summary>Whether every named game is staged.</summary>
    public bool HasAll(params AweGame[] games) => games.All(Has);

    /// <summary>The three generation-2 games — the ones with <c>RMAC</c> scenes and a walk grid.</summary>
    public IReadOnlyList<CorpusBuild> Generation2 => BuildsFor(
        AweGame.EmployeeOfTheMonth, AweGame.BattleForBikiniBottom, AweGame.ScoobyDoo2);

    /// <summary>The two generation-3 games — <c>SCEN</c> scenes and loose media.</summary>
    public IReadOnlyList<CorpusBuild> Generation3 => BuildsFor(AweGame.Movie, AweGame.LightsCameraPants);

    /// <summary>The five games that ship obfuscated script tables.</summary>
    public IReadOnlyList<CorpusBuild> ScriptGames => BuildsFor(
        AweGame.EmployeeOfTheMonth, AweGame.BattleForBikiniBottom, AweGame.ScoobyDoo2,
        AweGame.Movie, AweGame.LightsCameraPants);

    /// <summary>The generation-4 game — Nighty Nightmare, whose entities are text and flat records.</summary>
    public IReadOnlyList<CorpusBuild> Generation4 => BuildsFor(AweGame.NightyNightmare);

    /// <summary>The two games that ship Granny 1 <c>.grn</c> models.</summary>
    public IReadOnlyList<CorpusBuild> GrannyGames => BuildsFor(
        AweGame.JimmyVsNegatron, AweGame.EmployeeOfTheMonth);

    /// <summary>The five games that ship Granny 2 <c>.gr2</c> models.</summary>
    public IReadOnlyList<CorpusBuild> Gr2Games => BuildsFor(
        AweGame.BattleForBikiniBottom, AweGame.ScoobyDoo2, AweGame.Movie,
        AweGame.LightsCameraPants, AweGame.NightyNightmare);

    /// <summary>
    /// Pristine copies of the executables, kept beside the corpus. Tests that patch bytes work from
    /// these rather than the installed copies, which may already be patched.
    /// </summary>
    public string? BackupsDir => RepoRoot is null ? null : Path.Combine(RepoRoot, "Sample", "Backups");

    public bool HasBackups => BackupsDir is not null && Directory.Exists(BackupsDir);

    /// <summary>All <c>.omt</c> containers, including the stray one in the payload root.</summary>
    public IReadOnlyList<string> OmtFiles =>
        HasCorpus ? Directory.GetFiles(InstalledDir!, "*.omt", SearchOption.AllDirectories) : [];

    public IReadOnlyList<string> AseFiles =>
        AseDir is not null && Directory.Exists(AseDir) ? Directory.GetFiles(AseDir, "*.ASE") : [];

    public IReadOnlyList<string> GamFiles =>
        GamDir is not null && Directory.Exists(GamDir) ? Directory.GetFiles(GamDir, "*.gam") : [];

    private CorpusBuild[] BuildsFor(params AweGame[] games) =>
        games.Select(Build).OfType<CorpusBuild>().ToArray();

    private static string? Combine(string? root, string child) =>
        root is null ? null : Path.Combine(root, child);

    private static string? FindUpwards(string marker)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && directory is not null; i++, directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, marker)))
            {
                return directory.FullName;
            }
        }

        return null;
    }
}
