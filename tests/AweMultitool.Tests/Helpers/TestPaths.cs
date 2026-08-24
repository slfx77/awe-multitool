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
        return File.Exists(candidate) ? candidate : null;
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
