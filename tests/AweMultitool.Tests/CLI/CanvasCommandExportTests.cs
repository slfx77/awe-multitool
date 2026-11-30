using System.Buffers.Binary;
using System.CommandLine;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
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
    /// <summary>The common loose reader honors a positioned borrowed input and preserves it after success, refusal and cancellation.</summary>
    /// <param name="authoredMip">Whether the borrowed image contains DDS mips instead of GIF frames.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BorrowedSubresourceReaderPreservesPositionAndOwnership(bool authoredMip)
    {
        var payload = authoredMip ? AuthoredMipChain() : CabinetThumbnailImages.Gif();
        byte[] prefix = [7, 8, 9, 10, 11];
        byte[] encoded = [.. prefix, .. payload];
        using var stream = new MemoryStream(encoded, writable: false);
        stream.Position = prefix.Length;

        var prepared = TexturePreviewPreparation.ReadLoose(stream, "original.sbg", authoredMip ? 1 : 0,
            authoredMip ? 0 : 1, TestContext.Current.CancellationToken);

        Assert.Equal(1, prepared.Image.Width);
        Assert.Equal(1, prepared.Image.Height);
        byte[] expected = authoredMip ? [17, 34, 51, 128] : [0, 0, 255, 255];
        Assert.Equal(expected, prepared.Image.Rgba);
        Assert.Equal(prefix.Length, stream.Position);
        Assert.True(stream.CanRead);
        Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.ReadLoose(stream, "original.sbg",
            authoredMip ? 0 : 1, authoredMip ? 1 : 0, TestContext.Current.CancellationToken));
        Assert.Equal(prefix.Length, stream.Position);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();
        var error = Assert.ThrowsAny<OperationCanceledException>(() => TexturePreviewPreparation.ReadLoose(
            stream, "original.sbg", 0, 0, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(prefix.Length, stream.Position);
        var retained = new byte[payload.Length];
        stream.ReadExactly(retained);
        Assert.Equal(payload, retained);
        Assert.Equal(encoded, stream.ToArray());
    }

    /// <summary>Actual parser flags export independently authored frame or mip pixels beside the unchanged no-flag base export.</summary>
    /// <param name="authoredMip">Whether to select DDS mip one instead of GIF frame one.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitSubresourceFlagsPreservePixelsAndLegacyDefaults(bool authoredMip)
    {
        using var fixture = new OmtThumbnailFixture();
        var input = Path.Combine(fixture.Root, "input");
        Directory.CreateDirectory(input);
        var file = Path.Combine(input, "portrait.sbg");
        var payload = authoredMip ? AuthoredMipChain() : CabinetThumbnailImages.Gif();
        File.WriteAllBytes(file, payload);
        var output = Path.Combine(fixture.Root, "output");
        var legacy = Invoke([input, "-o", output, "-v"]);
        var selected = Invoke([file, "-o", output, "-v", authoredMip ? "--mip" : "--frame", "1"]);
        var explicitBase = Invoke([file, "-o", output, "--frame", "0"]);

        Assert.Equal(0, legacy.ExitCode);
        Assert.Equal(0, selected.ExitCode);
        Assert.Equal(0, explicitBase.ExitCode);
        Assert.Contains("Decoded 1 image(s)", legacy.Output, StringComparison.Ordinal);
        Assert.Contains("Decoded 1 image(s)", selected.Output, StringComparison.Ordinal);
        var selectedName = authoredMip ? "portrait.frame-0.mip-1" : "portrait.frame-1.mip-0";
        Assert.Contains(selectedName + " 1x1 32bpp", selected.Output, StringComparison.Ordinal);
        byte[] redPixel = [255, 0, 0, 255];
        var baseImage = new CanvasImage(authoredMip ? 2 : 1, authoredMip ? 2 : 1, 32,
            Enumerable.Repeat(redPixel, authoredMip ? 4 : 1).SelectMany(pixel => pixel).ToArray());
        var selectedImage = new CanvasImage(1, 1, 32, authoredMip ? [17, 34, 51, 128] : [0, 0, 255, 255]);
        AssertPixels(Path.Combine(output, "loose", "portrait.png"), baseImage);
        AssertPixels(Path.Combine(output, "portrait.frame-0.mip-0.png"), baseImage);
        AssertPixels(Path.Combine(output, selectedName + ".png"), selectedImage);
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var retained = new byte[payload.Length];
        exclusive.ReadExactly(retained);
        Assert.Equal(payload, retained);
    }

    /// <summary>Omitted selections stay null, explicit zero stays explicit, and invalid numbers never reach source work.</summary>
    [Fact]
    public void SubresourceParserDistinguishesAbsenceFromZeroAndRejectsInvalidIndices()
    {
        var command = CanvasCommand.Create();
        var frame = command.Options.OfType<Option<int?>>().Single(option => option.Name == "--frame");
        var mip = command.Options.OfType<Option<int?>>().Single(option => option.Name == "--mip");
        var omitted = command.Parse(["input"]);
        Assert.Empty(omitted.Errors);
        Assert.Null(omitted.GetValue(frame));
        Assert.Null(omitted.GetValue(mip));
        var selected = command.Parse(["input", "--frame", "0", "--mip", "0"]);
        Assert.Empty(selected.Errors);
        Assert.Equal(0, selected.GetValue(frame));
        Assert.Equal(0, selected.GetValue(mip));
        Assert.NotEmpty(command.Parse(["input", "--frame", "-1"]).Errors);
        Assert.NotEmpty(command.Parse(["input", "--mip", "-1"]).Errors);
        Assert.NotEmpty(command.Parse(["input", "--frame", "later"]).Errors);
        Assert.NotEmpty(command.Parse(["input", "--mip"]).Errors);
    }

    /// <summary>Directories, containers and unavailable stored subresources fail clearly without publishing substituted base pixels.</summary>
    /// <param name="kind">The independently authored source kind or directory.</param>
    /// <param name="frame">The requested frame index.</param>
    /// <param name="mip">The requested mip level.</param>
    [Theory]
    [InlineData("directory", 0, 0)]
    [InlineData("omt", 0, 0)]
    [InlineData("canvas", 0, 0)]
    [InlineData("gif", 2, 0)]
    [InlineData("gif", 0, 1)]
    [InlineData("dds", 1, 0)]
    [InlineData("dds", 0, 2)]
    public void UnsupportedSubresourceCannotPublishBasePixels(string kind, int frame, int mip)
    {
        using var fixture = new OmtThumbnailFixture();
        var input = Path.Combine(fixture.Root, "input");
        if (kind == "directory") Directory.CreateDirectory(input);
        else
        {
            var payload = kind switch
            {
                "omt" => StreamingOmtCarverFixture.Container([(32, fixture.Payload, true)]),
                "canvas" => fixture.Payload,
                "dds" => AuthoredMipChain(),
                _ => CabinetThumbnailImages.Gif()
            };
            File.WriteAllBytes(input, payload);
        }
        var output = Path.Combine(fixture.Root, "output");

        var result = Capture(() => CanvasCommand.ExecuteSubresource(input, output, true, frame, mip,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.False(Directory.Exists(output));
        if (kind is "directory" or "omt" or "canvas")
            Assert.Contains("one loose image file", result.Output, StringComparison.Ordinal);
        else Assert.Contains("Decoded 0 image(s), 1 failed", result.Output, StringComparison.Ordinal);
    }

    /// <summary>Cancellation wins before a locked source is inspected and cannot replace a previously completed selected PNG.</summary>
    [Fact]
    public void CanceledSubresourcePreservesExistingOutputAndOriginalToken()
    {
        using var fixture = new OmtThumbnailFixture();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var input = Path.Combine(fixture.Root, "portrait.gif");
        File.WriteAllBytes(input, CabinetThumbnailImages.Gif());
        var output = Path.Combine(fixture.Root, "output");
        Directory.CreateDirectory(output);
        var destination = Path.Combine(output, "portrait.frame-1.mip-0.png");
        byte[] previous = [7, 8, 9];
        File.WriteAllBytes(destination, previous);
        cancellation.Cancel();

        using (var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var error = Assert.ThrowsAny<OperationCanceledException>(() => CanvasCommand.ExecuteSubresource(
                input, output, false, 1, 0, cancellation.Token));
            Assert.Equal(cancellation.Token, error.CancellationToken);
        }

        Assert.Equal(previous, File.ReadAllBytes(destination));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories)));
    }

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

    /// <summary>Authored filenames that match earlier extension fallbacks cannot overwrite successful PNGs or reuse failed reservations.</summary>
    /// <param name="malformedFallback">Whether the first colliding image fails decoding after its output name is reserved.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthoredFallbackNamesRetainEverySuccessfulImage(bool malformedFallback)
    {
        using var fixture = new OmtThumbnailFixture();
        var input = Path.Combine(fixture.Root, "input");
        Directory.CreateDirectory(input);
        var first = new CanvasImage(1, 1, 32, [255, 0, 0, 128]);
        var fallback = new CanvasImage(1, 1, 32, [0, 0, 255, 64]);
        var authored = new CanvasImage(1, 1, 32, [0, 255, 0, 192]);
        var chained = new CanvasImage(1, 1, 32, [17, 34, 51, 255]);
        WriteImage(Path.Combine(input, "face.png"), first);
        var fallbackSource = Path.Combine(input, "face.tga");
        if (malformedFallback) File.WriteAllBytes(fallbackSource, [1, 2, 3]);
        else WriteImage(fallbackSource, fallback);
        WriteImage(Path.Combine(input, "face.tga.png"), authored);
        WriteImage(Path.Combine(input, "face.tga.png.png"), chained);
        var output = Path.Combine(fixture.Root, "output");

        var result = Invoke([input, "-o", output, "-v"]);

        Assert.Equal(malformedFallback ? 1 : 0, result.ExitCode);
        var count = malformedFallback ? 3 : 4;
        Assert.Contains($"Decoded {count} image(s)", result.Output, StringComparison.Ordinal);
        if (malformedFallback) Assert.Contains(", 1 failed", result.Output, StringComparison.Ordinal);
        var destination = Path.Combine(output, "loose");
        AssertPixels(Path.Combine(destination, "face.png"), first);
        if (malformedFallback) Assert.False(File.Exists(Path.Combine(destination, "face.tga.png")));
        else AssertPixels(Path.Combine(destination, "face.tga.png"), fallback);
        AssertPixels(Path.Combine(destination, "face.tga.png.png"), authored);
        AssertPixels(Path.Combine(destination, "face.tga.png.png.png"), chained);
        Assert.Equal(count, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        Assert.Contains("face.tga.png 1x1 32bpp", result.Output, StringComparison.Ordinal);
        Assert.Contains("face.tga.png.png 1x1 32bpp", result.Output, StringComparison.Ordinal);
    }

    /// <summary>A failed loose occurrence still reserves its name, with earlier and later committed pixels reported in discovery order.</summary>
    [Fact]
    public void FailedLooseCollisionKeepsReservedNameAndOrderedPartialSuccess()
    {
        using var fixture = new OmtThumbnailFixture();
        var input = Path.Combine(fixture.Root, "input");
        Directory.CreateDirectory(input);
        var first = new CanvasImage(1, 1, 32, [255, 0, 0, 128]);
        var last = new CanvasImage(1, 1, 32, [0, 0, 255, 64]);
        WriteImage(Path.Combine(input, "0.png"), first);
        File.WriteAllBytes(Path.Combine(input, "face.png"), [1, 2, 3]);
        WriteImage(Path.Combine(input, "face.tga"), last);
        WriteImage(Path.Combine(input, "tail.png"), first);
        var output = Path.Combine(fixture.Root, "output");

        var result = Capture(() => CanvasCommand.Execute(input, output, true,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Decoded 3 image(s), 1 failed", result.Output, StringComparison.Ordinal);
        var firstReport = result.Output.IndexOf("0 1x1 32bpp", StringComparison.Ordinal);
        var failureReport = result.Output.IndexOf("face:", StringComparison.Ordinal);
        var collisionReport = result.Output.IndexOf("face.tga 1x1 32bpp", StringComparison.Ordinal);
        var lastReport = result.Output.IndexOf("tail 1x1 32bpp", StringComparison.Ordinal);
        Assert.True(firstReport >= 0 && firstReport < failureReport && failureReport < collisionReport && collisionReport < lastReport,
            result.Output);
        var destination = Path.Combine(output, "loose");
        AssertPixels(Path.Combine(destination, "0.png"), first);
        AssertPixels(Path.Combine(destination, "face.tga.png"), last);
        AssertPixels(Path.Combine(destination, "tail.png"), first);
        Assert.False(File.Exists(Path.Combine(destination, "face.png")));
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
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

    /// <summary>Console I/O failure after publication keeps the original endpoint classification and already incremented success count.</summary>
    /// <param name="loose">Whether the broader loose-image policy recovers the reporting failure.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SuccessReportFailureRetainsPublishedImageAndEndpointCounts(bool loose)
    {
        using var fixture = new OmtThumbnailFixture();
        var input = Path.Combine(fixture.Root, loose ? "input" : "face.canvas");
        var expected = fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken);
        if (loose)
        {
            Directory.CreateDirectory(input);
            WriteImage(Path.Combine(input, "face.png"), expected);
        }
        else File.WriteAllBytes(input, fixture.Payload);
        var output = Path.Combine(fixture.Root, "output");
        var failure = new IOException("Original console write failure.");
        using var writer = new FailingCanvasReportWriter(failure);
        var previous = AnsiConsole.Console;
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        try
        {
            if (loose)
            {
                Assert.Equal(1, CanvasCommand.Execute(input, output, true,
                    cancellationToken: TestContext.Current.CancellationToken));
                Assert.Contains("face: Original console write failure.", writer.ToString(), StringComparison.Ordinal);
                Assert.Contains("Decoded 1 image(s), 1 failed", writer.ToString(), StringComparison.Ordinal);
            }
            else
            {
                var thrown = Assert.Throws<IOException>(() => CanvasCommand.Execute(input, output, true,
                    cancellationToken: TestContext.Current.CancellationToken));
                Assert.Same(failure, thrown);
            }
        }
        finally { AnsiConsole.Console = previous; }
        AssertPixels(loose ? Path.Combine(output, "loose", "face.png") : Path.Combine(output, "face.png"), expected);
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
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
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.No,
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

    /// <summary>Invokes the parser-bound production action using the same console scope as compatibility tests.</summary>
    /// <param name="arguments">Canvas arguments without the command name.</param>
    /// <returns>The actual CLI exit code and plain console output.</returns>
    private static (int ExitCode, string Output) Invoke(string[] arguments) => Capture(() =>
    {
        var parsed = CanvasCommand.Create().Parse(arguments);
        Assert.Empty(parsed.Errors);
        return parsed.Invoke();
    });

    /// <summary>Authors two distinct physical DDS levels with the same masks used by existing loose-image fixtures.</summary>
    /// <returns>A red two-by-two base followed by a one-pixel mip with distinct color and partial alpha.</returns>
    private static byte[] AuthoredMipChain()
    {
        var bytes = new byte[148];
        CabinetThumbnailImages.Dds().AsSpan(0, 128).CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0x2100F);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), 2);
        for (var pixel = 0; pixel < 4; pixel++)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(128 + pixel * 4), 0xFFFF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(144), 0x80112233);
        return bytes;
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
