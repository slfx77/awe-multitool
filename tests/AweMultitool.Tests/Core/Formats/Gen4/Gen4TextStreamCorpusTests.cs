using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool.Tests.Core.Formats.Gen4;

/// <summary>Checks the new borrowed text readers against the existing independently recorded Nighty Nightmare census.</summary>
/// <param name="paths">The explicitly staged private fixture roots.</param>
public sealed class Gen4TextStreamCorpusTests(TestPaths paths)
{
    /// <summary>Streamed definitions retain all recorded properties, duplicate keys and the last-wins button condition.</summary>
    [CorpusFact]
    public void StreamedDefinitionsMatchExistingCensus()
    {
        var build = paths.Build(AweGame.NightyNightmare);
        Assert.SkipWhen(build is null, "Nighty Nightmare is not staged.");
        var files = build!.DefFiles;
        Assert.Equal(269, files.Count);
        var records = 0;
        var duplicates = 0;
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            using var input = File.OpenRead(file);
            var definition = DefFile.Parse(input, Path.GetFileName(file), TestContext.Current.CancellationToken);
            records += definition.Entries.Count;
            if (definition.Entries.Count != definition.Resolved.Count) duplicates++;
            foreach (var key in definition.Resolved.Keys) keys.Add(key);
            Assert.True(input.CanRead);
        }
        Assert.Equal(4_387, records);
        Assert.Equal(145, keys.Count);
        Assert.Equal(38, duplicates);
        var button = build.File("DEF/menu/button1.def");
        Assert.NotNull(button);
        using var buttonInput = File.OpenRead(button!);
        Assert.Equal("click", DefFile.Parse(buttonInput, "button1.def", TestContext.Current.CancellationToken).Value("Condition1"));
    }

    /// <summary>One-pass stream classification preserves the recorded script, prose and empty-source totals.</summary>
    [CorpusFact]
    public void StreamedScriptClassificationMatchesExistingCensus()
    {
        var build = paths.Build(AweGame.NightyNightmare);
        Assert.SkipWhen(build is null, "Nighty Nightmare is not staged.");
        var files = build!.TextFiles;
        Assert.Equal(260, files.Count);
        var scripts = 0;
        var prose = 0;
        var empty = 0;
        foreach (var file in files)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            using var input = File.OpenRead(file);
            var script = Gen4ScriptFile.Parse(input, Path.GetFileName(file), TestContext.Current.CancellationToken);
            if (script.IsEmpty) empty++;
            else if (script.IsRecognizedScript) scripts++;
            else prose++;
            Assert.True(input.CanRead);
        }
        Assert.Equal(250, scripts);
        Assert.Equal(7, prose);
        Assert.Equal(3, empty);
    }
}
