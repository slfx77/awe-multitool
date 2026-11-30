using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Formats.Scene;
using AweMultitool.Tests.Core.Operations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Exercises real scene-command metadata and grid routes without changing their output layout or failure policy.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class SceneRecordExportCommandTests
{
    /// <summary>Duplicate scene names retain relative directories, chapter lines and the established walk-grid palette.</summary>
    [Fact]
    public void DirectoryOutputsPreserveRelativePathsAndGridPixels()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var text = Path.Combine(directory.Root, "text");
        var json = Path.Combine(directory.Root, "json");
        var grids = Path.Combine(directory.Root, "grids");
        var bytes = SceneFileSourceFixture.Create("generation2");
        Array.Resize(ref bytes, bytes.Length + 40);
        "DIRG"u8.CopyTo(bytes.AsSpan(272));
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(276), 2);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(280), 40);
        new byte[] { 1, 2, 3, 4 }.CopyTo(bytes, 296);
        var first = Write(input, Path.Combine("area-a", "room.scn"), bytes);
        Write(input, Path.Combine("area-b", "room.scn"), bytes);
        var chapter = new byte[260];
        BinaryPrimitives.WriteUInt16LittleEndian(chapter, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(chapter.AsSpan(2), 1);
        "Scenes\\room.sb5"u8.CopyTo(chapter.AsSpan(4));
        Write(input, Path.Combine("area-a", "chapter.loc"), chapter);

        var result = Capture(() => SceneCommand.Execute(input, text, json, grids, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("2 scene(s), 2 consuming every byte, 4 record(s)", result.Output);
        Assert.Contains("1 chapter index(es), 1 entry(s)", result.Output);
        Assert.Contains("2 walk grid(s), 0 minigame tile map(s)", result.Output);
        Assert.Equal(3, Directory.GetFiles(text, "*.txt", SearchOption.AllDirectories).Length);
        Assert.Equal(2, Directory.GetFiles(json, "*.json", SearchOption.AllDirectories).Length);
        Assert.Equal(Encoding.UTF8.GetBytes("start\tScenes\\room.sb5" + Environment.NewLine),
            File.ReadAllBytes(Path.Combine(text, "area-a", "chapter.txt")));
        var expectedText = "# room.scn generation 2, 312 of 312 byte(s)\n" +
            "offset\tcode\tversion\tlength\ttrailing\tblocks\tname\n" +
            "0\tCAMR\t22\t272\t0\t0\tcamera-two\n272\tGRID\t0\t40\t0\t0\t\n";
        Assert.Equal(Encoding.UTF8.GetBytes(expectedText), File.ReadAllBytes(Path.Combine(text, "area-a", "room.txt")));
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(json, "area-b", "room.json")));
        Assert.Equal(["name", "generation", "selfPath", "bytesConsumed", "length", "complete", "records"],
            document.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal(["CAMR", "GRID"], document.RootElement.GetProperty("records").EnumerateArray()
            .Select(record => record.GetProperty("code").GetString()));
        Assert.Equal(2, Directory.GetFiles(grids, "*.png", SearchOption.AllDirectories).Length);
        using var image = Image.Load<Rgba32>(Path.Combine(grids, "area-a", "room.grid0.png"));
        Assert.Equal((4, 4), (image.Width, image.Height));
        Assert.Equal(new Rgba32(0x4c, 0xaf, 0x50, 255), image[0, 0]);
        Assert.Equal(new Rgba32(0xff, 0xc1, 0x07, 255), image[1, 0]);
        Assert.Equal(new Rgba32(0xf4, 0x43, 0x36, 255), image[2, 0]);
        Assert.Equal(new Rgba32(0x21, 0x96, 0xf3, 255), image[3, 0]);
        Assert.Equal(new Rgba32(0, 0, 0, 0), image[0, 1]);
        using var exclusive = File.Open(first, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(bytes.Length, exclusive.Length);
    }

    /// <summary>Output publication failures propagate and leave earlier successful representations and source ownership intact.</summary>
    [Fact]
    public void OutputFailureKeepsEarlierOutputsAndClosesSource()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Write(directory.Root, "room.scn", SceneFileSourceFixture.Create("generation2"));
        var text = Path.Combine(directory.Root, "text");
        var json = Path.Combine(directory.Root, "json");
        var blocked = Path.Combine(json, "room.json");
        Directory.CreateDirectory(blocked);
        var sentinel = Write(blocked, "keep", new byte[] { 0xff, 0x00 });

        var error = Record.Exception(() => Capture(() => SceneCommand.Execute(input, text, json, null, false,
            TestContext.Current.CancellationToken)));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.True(File.Exists(Path.Combine(text, "room.txt")));
        Assert.Equal(new byte[] { 0xff, 0x00 }, File.ReadAllBytes(sentinel));
        Assert.Equal(blocked, Assert.Single(Directory.GetFileSystemEntries(json)));
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(272, exclusive.Length);
    }

    /// <summary>Writes only a small owned input fixture below a test's output root.</summary>
    /// <param name="root">The owned fixture directory.</param>
    /// <param name="relative">The source-relative file identity.</param>
    /// <param name="bytes">The independently prepared payload.</param>
    /// <returns>The fixture's exact path.</returns>
    private static string Write(string root, string relative, byte[] bytes)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>Captures command output while restoring the process console even when the command throws.</summary>
    /// <param name="execute">The real command invocation.</param>
    /// <returns>The command's unchanged exit code and rendered text.</returns>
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
