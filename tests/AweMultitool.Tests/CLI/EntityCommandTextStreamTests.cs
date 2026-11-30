using System.Text;
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Operations;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Preserves real CLI text classification, Windows-1252 export bytes, source identity and input-failure policy.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class EntityCommandTextStreamTests
{
    /// <summary>Definitions retain case-insensitive last-wins keys while scripts preserve labels, whitespace and embedded carriage returns.</summary>
    [Fact]
    public void MixedDirectoryKeepsTextBytesRelativePathsAndClassification()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var output = Path.Combine(directory.Root, "output");
        var json = Path.Combine(directory.Root, "json");
        var grids = Path.Combine(directory.Root, "grids");
        var paths = new[]
        {
            Write(input, Path.Combine("area-a", "shared[one].DEF"),
                " \tCondition1 = rollover \r\nCaption=caf\u00e9 \u0080\r\ncondition1=click\nOdd=left\rright\nnot a property\n"),
            Write(input, Path.Combine("area-b", "shared[one].def"), "Name=Other\n"),
            Write(input, Path.Combine("area-a", "run.TXT"),
                "\r\r  *entr\u00e9e\r\r\n\tTaLK caf\u00e9 \u0091q\u0092\r\n  SET var 1\r  SET second 2\n\n"),
            Write(input, Path.Combine("area-b", "run.txt"), "print done"),
            Write(input, Path.Combine("area-c", "labels.txt"), "\t *only\n"),
            Write(input, "legal.TXT", "A game legal notice\n"),
            Write(input, "mixed.txt", "print recognized\nNotAVerb prose\n"),
            Write(input, "blank.txt", "\r\n \t\r\n\r"),
            Write(input, "empty.txt", "")
        };

        var result = Capture(() => EntityCommand.Execute(input, output, json, grids, true,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("2 class description(s)", result.Output);
        Assert.Contains("3 script(s), 2 prose, 2 empty", result.Output);
        Assert.Contains("shared[one].DEF 3 key(s)", result.Output);
        Assert.Contains("run.TXT 3 line(s)", result.Output);
        Assert.DoesNotContain("legal.TXT", result.Output);
        Assert.DoesNotContain("mixed.txt", result.Output);
        Assert.DoesNotContain("blank.txt", result.Output);
        Assert.Equal(5, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        AssertBytes(output, Path.Combine("area-a", "shared[one].def.txt"),
            "Condition1=click\nCaption=café €\nOdd=left\rright\n");
        AssertBytes(output, Path.Combine("area-b", "shared[one].def.txt"), "Name=Other\n");
        AssertBytes(output, Path.Combine("area-a", "run.script.txt"),
            "  *entrée\n\tTaLK café ‘q’\n  SET var 1\r  SET second 2\n");
        AssertBytes(output, Path.Combine("area-b", "run.script.txt"), "print done\n");
        AssertBytes(output, Path.Combine("area-c", "labels.script.txt"), "\t *only\n");
        Assert.False(Directory.Exists(json));
        Assert.False(Directory.Exists(grids));
        foreach (var path in paths)
        {
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(exclusive.CanWrite);
        }
    }

    /// <summary>Direct text sources preserve flat filenames, decoded bytes and successful input-handle retirement.</summary>
    /// <param name="definition">Whether to select class definitions rather than command scripts.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectSourcesKeepFlatDestinations(bool definition)
    {
        using var directory = new ModelExportTestDirectory();
        var input = Write(directory.Root, Path.Combine("source", definition ? "item[one].DeF" : "item[one].TxT"),
            definition ? "Caption=caf\u00e9\r\n" : "  PRINT caf\u00e9\r\n");
        var output = Path.Combine(directory.Root, "output");

        var result = Capture(() => EntityCommand.Execute(input, output, null, null, true,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        var filename = definition ? "item[one].def.txt" : "item[one].script.txt";
        Assert.Equal(Path.Combine(output, filename), Assert.Single(Directory.GetFiles(output)));
        AssertBytes(output, filename, definition ? "Caption=café\n" : "  PRINT café\n");
        Assert.Contains(definition ? "item[one].DeF 1 key(s)" : "item[one].TxT 1 line(s)", result.Output);
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    /// <summary>Pre-canceled text commands preserve their token and publish no output tree.</summary>
    /// <param name="definition">Whether the source is a definition or script.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreCancellationDoesNotOpenOrPublishText(bool definition)
    {
        using var directory = new ModelExportTestDirectory();
        var input = Write(directory.Root, definition ? "source.def" : "source.txt", definition ? "Name=actor" : "print actor");
        var output = Path.Combine(directory.Root, "output");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var error = Assert.ThrowsAny<OperationCanceledException>(() => EntityCommand.Execute(
            input, output, output, output, false, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.False(Directory.Exists(output));
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>An unavailable text source reports the established failure exit and leaves the output tree absent.</summary>
    /// <param name="definition">Whether the denied input is a definition or script.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LockedTextSourceReportsFailureWithoutOutput(bool definition)
    {
        using var directory = new ModelExportTestDirectory();
        var input = Write(directory.Root, definition ? "source.def" : "source.txt", definition ? "Name=actor" : "print actor");
        var output = Path.Combine(directory.Root, "output");
        using var locked = File.Open(input, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = Capture(() => EntityCommand.Execute(input, output, null, null, true,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Error:", result.Output);
        Assert.DoesNotContain("class description(s)", result.Output);
        Assert.DoesNotContain("script(s)", result.Output);
        Assert.False(Directory.Exists(output));
    }

    /// <summary>A failed source does not suppress later recognized files or discard an earlier completed output.</summary>
    [Fact]
    public void LockedEntryKeepsSuccessfulSiblingExports()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        Write(input, "a.def", "Name=first");
        var denied = Write(input, "b.txt", "print denied");
        Write(input, "c.txt", "print last");
        var output = Path.Combine(directory.Root, "output");
        using var locked = File.Open(denied, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = Capture(() => EntityCommand.Execute(input, output, null, null, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Error:", result.Output);
        Assert.Contains("1 class description(s)", result.Output);
        Assert.Contains("1 script(s), 0 prose, 0 empty", result.Output);
        Assert.Equal(2, Directory.GetFiles(output).Length);
        AssertBytes(output, "a.def.txt", "Name=first\n");
        AssertBytes(output, "c.script.txt", "print last\n");
    }

    /// <summary>Writes independently chosen byte values; C1 literals deliberately represent Windows-1252 source bytes.</summary>
    /// <param name="root">The owned source directory.</param>
    /// <param name="relative">The original source-relative identity.</param>
    /// <param name="encodedText">Latin-1 code units used as exact source bytes, including Windows-1252 C1 values.</param>
    /// <returns>The fixture's exact source path.</returns>
    private static string Write(string root, string relative, string encodedText)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(encodedText));
        return path;
    }

    /// <summary>Checks exact output encoding, including the absence of a BOM and preservation of authored internal CR characters.</summary>
    /// <param name="root">The selected output directory.</param>
    /// <param name="relative">The expected output identity.</param>
    /// <param name="text">The independently specified decoded representation.</param>
    private static void AssertBytes(string root, string relative, string text) =>
        Assert.Equal(Encoding.UTF8.GetBytes(text), File.ReadAllBytes(Path.Combine(root, relative)));

    /// <summary>Captures the existing command presentation and restores the global console on success or failure.</summary>
    /// <param name="execute">The real CLI workflow invocation.</param>
    /// <returns>The original command exit and rendered plain text.</returns>
    private static (int ExitCode, string Output) Capture(Func<int> execute)
    {
        var previous = AnsiConsole.Console;
        using var writer = new StringWriter();
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        AnsiConsole.Console.Profile.Width = 512;
        try { return (execute(), writer.ToString()); }
        finally { AnsiConsole.Console = previous; }
    }
}
