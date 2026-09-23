using AweMultitool.Core.Formats.Script;

namespace AweMultitool.Tests.Core.Formats.Script;

/// <summary>
///     Acceptance gates for the obfuscated script and dialogue tables. The format carries no magic, no
///     version and no checksum, so exact byte consumption is the only integrity check it has — which is
///     why these tests assert it per file rather than merely counting lines.
/// </summary>
public sealed class ScriptTableCorpusTests(TestPaths paths)
{
    // Measured over the five staged builds with the extensions the format uses. The candidate count
    // exceeds the table count because Employee of the Month ships its save slots under .sb2.
    private const int ExpectedCandidates = 1235;
    private const int ExpectedTables = 1133;
    private const int ExpectedEmptyTables = 5;
    private const int ExpectedRejected = 102;
    private const int ExpectedLines = 14419;
    private const int ExpectedDialogueTables = 258;
    private const int ExpectedScriptTables = 875;

    // The plausibility limits in ScriptTableFile are set against these.
    private const int ExpectedLongestTable = 384;
    private const int ExpectedLongestLine = 368;

    // Bytes in 0x80-0x9F, which Windows-1252 maps to typography and Latin-1 maps to C1 controls.
    private const int ExpectedWindows1252Bytes = 650;

    [CorpusFact]
    public void EveryScriptTableParsesAndConsumesItsBytesExactly()
    {
        var builds = paths.ScriptGames;
        Assert.SkipUnless(builds.Count == 5, "Sample corpus not present.");

        var candidates = 0;
        var tables = 0;
        var empty = 0;
        var rejected = 0;
        var lines = 0;
        var dialogue = 0;

        foreach (var file in builds.SelectMany(build => build.ScriptFiles))
        {
            candidates++;
            var data = File.ReadAllBytes(file);

            if (!ScriptTableFile.IsScriptTable(data))
            {
                rejected++;
                continue;
            }

            var table = ScriptTableFile.Parse(data, Path.GetFileName(file));

            // The whole proof of the layout: every byte is either a length word or a payload byte
            // counted by one, so landing anywhere but the end means something was read wrong.
            Assert.Equal(data.Length, table.BytesConsumed);

            tables++;
            lines += table.Lines.Count;
            if (table.IsEmpty)
            {
                empty++;
            }

            if (table.Kind == ScriptTableKind.Dialogue)
            {
                dialogue++;
            }
        }

        Assert.Equal(ExpectedCandidates, candidates);
        Assert.Equal(ExpectedTables, tables);
        Assert.Equal(ExpectedEmptyTables, empty);
        Assert.Equal(ExpectedRejected, rejected);
        Assert.Equal(ExpectedLines, lines);
        Assert.Equal(ExpectedDialogueTables, dialogue);
        Assert.Equal(ExpectedScriptTables, tables - dialogue);
    }

    /// <summary>
    ///     Everything the sniffer turns away is a save file, and nothing it turns away is a script.
    /// </summary>
    /// <remarks>
    ///     Employee of the Month installs a hundred save slots plus a quick save under the same
    ///     extension its scripts use, and Battle for Bikini Bottom installs <c>users.sb3</c>. All 102
    ///     declare no lines and then carry bytes anyway, so the exact-consumption rule rejects them with
    ///     no heuristic — while the five tables that legitimately declare no lines are exactly two bytes
    ///     long and pass.
    /// </remarks>
    [CorpusFact]
    public void TheSaveFilesSharingTheScriptExtensionsAreRejected()
    {
        var builds = paths.ScriptGames;
        Assert.SkipUnless(builds.Count == 5, "Sample corpus not present.");

        var rejected = builds
            .SelectMany(build => build.ScriptFiles)
            .Where(file => !ScriptTableFile.IsScriptTable(File.ReadAllBytes(file)))
            .Select(file => Path.GetFileName(file))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(ExpectedRejected, rejected.Count);
        Assert.All(rejected, name =>
            Assert.True(
                name.StartsWith("slot", StringComparison.OrdinalIgnoreCase) ||
                name is "quick.sb2" or "users.sb3",
                $"'{name}' was rejected but is not a known save file."));
    }

    /// <summary>
    ///     The text is Windows-1252, and reverting to Latin-1 would destroy 650 bytes silently.
    /// </summary>
    /// <remarks>
    ///     Latin-1 maps 0x80-0x9F to C1 control characters, which are invisible — so the line counts
    ///     would stay right while every apostrophe and ellipsis in five games' dialogue disappeared.
    ///     This asserts on the control range specifically, so that regression fails loudly.
    /// </remarks>
    [CorpusFact]
    public void TypographyDecodesAsWindows1252RatherThanControlCharacters()
    {
        var builds = paths.ScriptGames;
        Assert.SkipUnless(builds.Count == 5, "Sample corpus not present.");

        var typography = 0;

        foreach (var file in builds.SelectMany(build => build.ScriptFiles))
        {
            var data = File.ReadAllBytes(file);
            if (!ScriptTableFile.IsScriptTable(data))
            {
                continue;
            }

            foreach (var line in ScriptTableFile.Parse(data, Path.GetFileName(file)).Lines)
            {
                foreach (var character in line.Text)
                {
                    Assert.False(
                        character is >= '\u0080' and <= '\u009F',
                        $"'{Path.GetFileName(file)}' line {line.Index} decoded U+{(int)character:X4} " +
                        $"as a C1 control, which means it went through Latin-1.");

                    // U+2019 right single quote, U+2026 ellipsis, U+2013 en dash.
                    if (character is '\u2019' or '\u2026' or '\u2013')
                    {
                        typography++;
                    }
                }
            }
        }

        Assert.Equal(ExpectedWindows1252Bytes, typography);
    }

    /// <summary>The plausibility limits are set above what the shipped data actually contains.</summary>
    [CorpusFact]
    public void NoTableExceedsThePlausibilityLimits()
    {
        var builds = paths.ScriptGames;
        Assert.SkipUnless(builds.Count == 5, "Sample corpus not present.");

        var longestTable = 0;
        var longestLine = 0;

        foreach (var file in builds.SelectMany(build => build.ScriptFiles))
        {
            var data = File.ReadAllBytes(file);
            if (!ScriptTableFile.IsScriptTable(data))
            {
                continue;
            }

            var table = ScriptTableFile.Parse(data, Path.GetFileName(file));
            longestTable = Math.Max(longestTable, table.Lines.Count);
            foreach (var line in table.Lines)
            {
                longestLine = Math.Max(longestLine, line.ByteCount);
            }
        }

        Assert.Equal(ExpectedLongestTable, longestTable);
        Assert.Equal(ExpectedLongestLine, longestLine);
    }

    /// <summary>
    ///     Each game contributes the tables and lines it is known to, so a regression that loses one
    ///     game's worth of content cannot hide inside a correct corpus total.
    /// </summary>
    [CorpusTheory]
    [InlineData(AweGame.EmployeeOfTheMonth, 220, 3002)]
    [InlineData(AweGame.BattleForBikiniBottom, 159, 2229)]
    [InlineData(AweGame.ScoobyDoo2, 369, 2421)]
    [InlineData(AweGame.Movie, 247, 3205)]
    [InlineData(AweGame.LightsCameraPants, 138, 3562)]
    public void EachGameContributesItsOwnTables(AweGame game, int expectedTables, int expectedLines)
    {
        var build = paths.Build(game);
        Assert.SkipWhen(build is null, $"{game} is not staged.");

        var tables = 0;
        var lines = 0;

        foreach (var file in build!.ScriptFiles)
        {
            var data = File.ReadAllBytes(file);
            if (!ScriptTableFile.IsScriptTable(data))
            {
                continue;
            }

            tables++;
            lines += ScriptTableFile.Parse(data, Path.GetFileName(file)).Lines.Count;
        }

        Assert.Equal(expectedTables, tables);
        Assert.Equal(expectedLines, lines);
    }
}