using System.Buffers.Binary;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Archives;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks real PNG outputs and CLI compatibility through the common texture operation.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class CanvasCommandExportTests
{
    /// <summary>A failed live canvas cannot consume bytes beyond its recorded range or suppress the following valid image.</summary>
    /// <param name="truncatedRange">Whether intact adjacent payload bytes lie outside the first entry's declared extent.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContainerFailureRetainsFollowingOutputAndHonorsDeclaredLeafRange(bool truncatedRange)
    {
        using var fixture = new OmtThumbnailFixture();
        var first = fixture.Payload.ToArray();
        if (!truncatedRange) "bad!"u8.CopyTo(first);
        var container = StreamingOmtCarverFixture.Container(
            [(32, first, true), (128, fixture.Payload, true)]);
        var directory = BinaryPrimitives.ReadInt32BigEndian(container.AsSpan(4));
        "Canv"u8.CopyTo(container.AsSpan(directory + 4));
        container[directory + 25] = (byte)'a';
        container[directory + 39] = (byte)'b';
        if (truncatedRange)
        {
            BinaryPrimitives.WriteInt32BigEndian(container.AsSpan(directory + 20), first.Length - 1);
            Assert.Equal(fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken).Rgba,
                OmCvDecoder.Decode(container.AsSpan(32, first.Length)).Rgba);
        }
        var input = Path.Combine(fixture.Root, "bank.omt");
        File.WriteAllBytes(input, container);
        var output = Path.Combine(fixture.Root, "output");

        var result = Capture(() => CanvasCommand.Execute(input, output, true,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("a:", result.Output, StringComparison.Ordinal);
        Assert.Contains("b 3x2 32bpp", result.Output, StringComparison.Ordinal);
        Assert.Contains("Decoded 1 image(s), 1 failed", result.Output, StringComparison.Ordinal);
        var destination = Path.Combine(output, "bank", "b.png");
        AssertPixels(destination, fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories)));
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(container.Length, exclusive.Length);
    }

    /// <summary>A raw file keeps flat CLI output while the operation honors a caller-selected nested destination.</summary>
    [Fact]
    public void RawPayloadUsesCapturedDestinationAndKeepsCliMetadata()
    {
        using var fixture = new OmtThumbnailFixture();
        var input = Path.Combine(fixture.Root, "face.canvas");
        File.WriteAllBytes(input, fixture.Payload);
        var expected = fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken);
        var explicitDirectory = Path.Combine(fixture.Root, "chosen", "nested");

        var image = TextureExportOperation.ExecutePayload(fixture.Payload, "portrait", explicitDirectory);
        var output = Path.Combine(fixture.Root, "cli");
        var result = Capture(() => CanvasCommand.Execute(input, output, true,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(expected.Rgba, image.Rgba);
        AssertPixels(Path.Combine(explicitDirectory, "portrait.png"), expected);
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("face 3x2 32bpp", result.Output, StringComparison.Ordinal);
        Assert.Contains("Decoded 1 image(s)", result.Output, StringComparison.Ordinal);
        AssertPixels(Path.Combine(output, "face.png"), expected);
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
    }

    /// <summary>A directory's decoded container payload still suppresses loose images unless explicitly requested.</summary>
    /// <param name="loose">The existing nullable CLI override.</param>
    /// <param name="count">The expected number of successfully written images.</param>
    [Theory]
    [InlineData(null, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void DirectoryKeepsLooseDefaultsAndRelativeOutput(bool? loose, int count)
    {
        using var fixture = new OmtThumbnailFixture();
        var input = Path.Combine(fixture.Root, "input");
        var portraits = Path.Combine(input, "portraits");
        Directory.CreateDirectory(portraits);
        File.WriteAllBytes(Path.Combine(input, "raw.omt"), fixture.Payload);
        var expected = fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken);
        WriteImage(Path.Combine(portraits, "face.png"), expected);
        var output = Path.Combine(fixture.Root, "output");

        var result = Capture(() => CanvasCommand.Execute(input, output, false, loose,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"Decoded {count} image(s)", result.Output, StringComparison.Ordinal);
        Assert.Equal(count, Directory.GetFiles(output, "*.png", SearchOption.AllDirectories).Length);
        AssertPixels(Path.Combine(output, "raw.png"), expected);
        if (loose is true)
            AssertPixels(Path.Combine(output, "loose", "portraits", "face.png"), expected);
        else
            Assert.False(Directory.Exists(Path.Combine(output, "loose")));
    }

    /// <summary>Loose-only discovery keeps suffix winners, continues past malformed files and reports exact partial counts.</summary>
    [Fact]
    public void LooseCollisionAndMalformedImageRetainSuccessfulOutputs()
    {
        using var fixture = new OmtThumbnailFixture();
        var input = Path.Combine(fixture.Root, "input");
        var portraits = Path.Combine(input, "portraits");
        Directory.CreateDirectory(portraits);
        var first = new CanvasImage(1, 1, 32, [255, 0, 0, 128]);
        var second = new CanvasImage(1, 1, 32, [0, 0, 255, 64]);
        File.WriteAllBytes(Path.Combine(portraits, "bad.png"), [1, 2, 3]);
        WriteImage(Path.Combine(portraits, "face.png"), first);
        WriteImage(Path.Combine(portraits, "face.tga"), second);
        var output = Path.Combine(fixture.Root, "output");

        var result = Capture(() => CanvasCommand.Execute(input, output, true,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Decoded 2 image(s), 1 failed", result.Output, StringComparison.Ordinal);
        Assert.Contains("face.tga 1x1 32bpp", result.Output, StringComparison.Ordinal);
        AssertPixels(Path.Combine(output, "loose", "portraits", "face.png"), first);
        AssertPixels(Path.Combine(output, "loose", "portraits", "face.tga.png"), second);
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>The raw endpoint still propagates output I/O faults while loose batches report them as failed items.</summary>
    [Fact]
    public void OutputIoFailureRetainsEndpointClassification()
    {
        using var fixture = new OmtThumbnailFixture();
        var raw = Path.Combine(fixture.Root, "raw.canvas");
        File.WriteAllBytes(raw, fixture.Payload);
        var input = Path.Combine(fixture.Root, "input");
        Directory.CreateDirectory(input);
        WriteImage(Path.Combine(input, "face.png"), fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken));
        var output = Path.Combine(fixture.Root, "output-file");
        File.WriteAllText(output, "preserve me");

        Assert.ThrowsAny<IOException>(() => CanvasCommand.Execute(raw, output, false,
            cancellationToken: TestContext.Current.CancellationToken));
        var result = Capture(() => CanvasCommand.Execute(input, output, false,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Decoded 0 image(s), 1 failed", result.Output, StringComparison.Ordinal);
        Assert.Equal("preserve me", File.ReadAllText(output));
    }

    /// <summary>Captures the real CLI's plain console output and restores the process console even on failure.</summary>
    /// <param name="execute">The synchronous command under test.</param>
    /// <returns>The returned exit code and emitted text.</returns>
    private static (int ExitCode, string Output) Capture(Func<int> execute)
    {
        var previous = AnsiConsole.Console;
        using var writer = new StringWriter();
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer), Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        try
        {
            return (execute(), writer.ToString());
        }
        finally
        {
            AnsiConsole.Console = previous;
        }
    }

    /// <summary>Writes tiny independent PNG input pixels; the decoder must sniff their format rather than trust the extension.</summary>
    /// <param name="path">A fixture-owned loose source path.</param>
    /// <param name="pixels">The exact RGBA fixture colors and dimensions.</param>
    private static void WriteImage(string path, CanvasImage pixels)
    {
        using var image = Image.LoadPixelData<Rgba32>(pixels.Rgba, pixels.Width, pixels.Height);
        image.SaveAsPng(path);
    }

    /// <summary>Decodes the actual output file and checks every color and alpha byte.</summary>
    /// <param name="path">The exact expected PNG destination.</param>
    /// <param name="expected">The independently supplied expected pixels and dimensions.</param>
    private static void AssertPixels(string path, CanvasImage expected)
    {
        using var image = Image.Load<Rgba32>(path);
        Assert.Equal(expected.Width, image.Width);
        Assert.Equal(expected.Height, image.Height);
        var pixels = new byte[expected.Rgba.Length];
        image.CopyPixelDataTo(pixels);
        Assert.Equal(expected.Rgba, pixels);
    }
}
