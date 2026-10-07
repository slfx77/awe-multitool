using System.Buffers.Binary;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Tests.Core.Formats.Archives;
using AweMultitool.Tests.Core.Operations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks carving command compatibility through real streamed inputs and published output files.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class CarveCommandStreamTests
{
    /// <summary>Listing retains filtering and skip counts without creating an output directory.</summary>
    /// <param name="kind">The optional command-line kind filter.</param>
    /// <param name="includeAll">Whether duplicate and silent findings are included.</param>
    /// <param name="expectedCount">The number of reported findings after both filters.</param>
    /// <param name="hasSkippedAudio">Whether duplicate and silent skip counts should be shown.</param>
    [Theory]
    [InlineData(null, false, 3, true)]
    [InlineData(null, true, 5, false)]
    [InlineData(CarvedKind.Wave, false, 1, true)]
    [InlineData(CarvedKind.Canvas, false, 1, false)]
    public void ListRetainsKindAndAllFiltersWithoutWriting(
        CarvedKind? kind, bool includeAll, int expectedCount, bool hasSkippedAudio)
    {
        using var directory = new ModelExportTestDirectory();
        var input = WriteMixedContainer(directory.Root);
        var output = Path.Combine(directory.Root, "uncreated-output");

        var result = Capture(() => CarveCommand.Execute(input, output, true, kind, includeAll,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"Recovered {expectedCount} unique asset(s)", result.Output);
        Assert.Equal(hasSkippedAudio, result.Output.Contains("1 duplicated a live chunk", StringComparison.Ordinal));
        Assert.Equal(hasSkippedAudio, result.Output.Contains("1 silent", StringComparison.Ordinal));
        Assert.False(Directory.Exists(output));
        Assert.DoesNotContain("Written to", result.Output);
        if (includeAll)
        {
            Assert.Contains("(duplicate)", result.Output);
            Assert.Contains("(silent)", result.Output);
        }
    }

    /// <summary>A large unreferenced gap is scanned without becoming a container-sized managed allocation in the CLI.</summary>
    [Fact]
    public void ListDoesNotAllocateWholeContainer()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        const int directoryOffset = 4 * 1024 * 1024;
        var input = Path.Combine(directory.Root, "large.omt");
        var output = Path.Combine(directory.Root, "uncreated-output");
        using (var source = File.Create(input))
        {
            source.Write("0MF2"u8);
            Span<byte> offset = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(offset, directoryOffset);
            source.Write(offset);
            source.Position = 128;
            source.Write(StreamingOmtCarverFixture.Wave([1, 2, 3, 4]));
            source.SetLength(directoryOffset + 8);
        }
        var token = TestContext.Current.CancellationToken;
        _ = Capture(() => CarveCommand.Execute(input, output, true, null, false, token));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = Capture(() => CarveCommand.Execute(input, output, true, null, false, token));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Recovered 1 unique asset(s)", result.Output);
        Assert.True(allocated < directoryOffset,
            $"Carve listing allocated {allocated} bytes for a {directoryOffset}-byte mostly unused container.");
        Assert.False(Directory.Exists(output));
    }

    /// <summary>Mixed recovery preserves exact wave and shape bytes and the canvas's independently encoded pixels.</summary>
    [Fact]
    public void MixedRecoveryKeepsNamesPixelsAndReportedDestination()
    {
        using var directory = new ModelExportTestDirectory();
        var input = WriteMixedContainer(directory.Root);
        var output = Path.Combine(directory.Root, "output[carved]");

        var result = Capture(() => CarveCommand.Execute(input, output, false, null, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Recovered 3 unique asset(s) — 1 canvas, 1 shape, 1 wave", result.Output);
        Assert.Contains($"Written to {output}", result.Output);
        var destination = Path.Combine(output, "fixture");
        var wave = StreamingOmtCarverFixture.Wave([9, 10, 11, 12]);
        Assert.Equal(wave, File.ReadAllBytes(Path.Combine(destination, "wave_00000400.wav")));
        var nested = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        Assert.Equal(StreamingOmtCarverFixture.Shape(nested),
            File.ReadAllBytes(Path.Combine(destination, "shape_00000200.bin")));
        using var image = Image.Load<Rgba32>(Path.Combine(destination, "canvas_00000180.png"));
        Assert.Equal(16, image.Width);
        Assert.Equal(1, image.Height);
        var surface = new byte[64];
        nested.CopyTo(surface, 0);
        for (var x = 0; x < image.Width; x++)
            Assert.Equal(new Rgba32(surface[x * 4 + 1], surface[x * 4 + 2], surface[x * 4 + 3], 255), image[x, 0]);
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>An existing output file is replaced, preserving the command's overwrite default.</summary>
    [Fact]
    public void ExistingRecoveredFileIsOverwritten()
    {
        using var directory = new ModelExportTestDirectory();
        var wave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var input = WriteContainer(directory.Root, [(128, wave, false)]);
        var output = Path.Combine(directory.Root, "output");
        var destination = Path.Combine(output, "fixture");
        Directory.CreateDirectory(destination);
        var path = Path.Combine(destination, "wave_00000080.wav");
        File.WriteAllText(path, "existing output");

        var result = Capture(() => CarveCommand.Execute(input, output, false, null, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(wave, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(destination));
    }

    /// <summary>A middle blocked destination is reported in scan order while earlier and later successful payloads remain.</summary>
    [Fact]
    public void IndividualOutputFailureDoesNotDiscardLaterSuccess()
    {
        using var directory = new ModelExportTestDirectory();
        var first = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var second = StreamingOmtCarverFixture.Wave([5, 6, 7, 8]);
        var third = StreamingOmtCarverFixture.Wave([9, 10, 11, 12]);
        var input = WriteContainer(directory.Root, [(128, first, false), (256, second, false), (384, third, false)]);
        var output = Path.Combine(directory.Root, "output");
        var destination = Path.Combine(output, "fixture");
        var blocked = Path.Combine(destination, "wave_00000100.wav");
        Directory.CreateDirectory(blocked);
        var marker = Path.Combine(blocked, "retain.txt");
        File.WriteAllText(marker, "retain");

        var result = Capture(() => CarveCommand.Execute(input, output, false, null, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("wave_00000100:", result.Output);
        Assert.Contains("Recovered 3 unique asset(s) — 3 wave, 1 failed", result.Output);
        var firstReport = result.Output.IndexOf("Wave @128", StringComparison.Ordinal);
        var secondReport = result.Output.IndexOf("Wave @256", StringComparison.Ordinal);
        var failureReport = result.Output.IndexOf("wave_00000100:", StringComparison.Ordinal);
        var thirdReport = result.Output.IndexOf("Wave @384", StringComparison.Ordinal);
        Assert.True(firstReport >= 0 && firstReport < secondReport && secondReport < failureReport && failureReport < thirdReport,
            result.Output);
        Assert.Equal("retain", File.ReadAllText(marker));
        Assert.Equal(first, File.ReadAllBytes(Path.Combine(destination, "wave_00000080.wav")));
        Assert.Equal(third, File.ReadAllBytes(Path.Combine(destination, "wave_00000180.wav")));
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Unrecognized input is ignored, while recognized malformed containers retain their failure result.</summary>
    [Fact]
    public void NonOmtAndMalformedInputKeepDistinctResults()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var input = Path.Combine(directory.Root, "fixture.omt");
        var output = Path.Combine(directory.Root, "output");
        File.WriteAllBytes(input, [1, 2, 3]);

        var ignored = Capture(() => CarveCommand.Execute(input, output, false, null, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, ignored.ExitCode);
        Assert.Contains("No unique content found.", ignored.Output);
        var malformed = new byte[8];
        "0MF2"u8.CopyTo(malformed);
        BinaryPrimitives.WriteInt32BigEndian(malformed.AsSpan(4), int.MaxValue);
        File.WriteAllBytes(input, malformed);

        var failed = Capture(() => CarveCommand.Execute(input, output, false, null, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, failed.ExitCode);
        Assert.Contains("fixture.omt: OMT directory offset 2147483647 lies outside the 8-byte file.", failed.Output);
        Assert.False(Directory.Exists(output));
    }

    /// <summary>The unsupported shape revision remains an explicit decoder exception rather than a successful empty result.</summary>
    [Fact]
    public void UnsupportedShapeRevisionStillPropagates()
    {
        using var directory = new ModelExportTestDirectory();
        var input = WriteContainer(directory.Root, [(8, StreamingOmtCarverFixture.Shape([], version: 3), false)]);
        var output = Path.Combine(directory.Root, "output");

        Assert.Throws<NotSupportedException>(() => Capture(() => CarveCommand.Execute(
            input, output, false, null, false, TestContext.Current.CancellationToken)));

        Assert.False(Directory.Exists(output));
    }

    /// <summary>Cancellation takes precedence over source lookup and creates no output; uncanceled missing input returns failure.</summary>
    [Fact]
    public void PreCancellationAndMissingInputPreserveContracts()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "absent.omt");
        var output = Path.Combine(directory.Root, "output");
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        canceled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => CarveCommand.Execute(
            input, output, false, null, false, canceled.Token));
        var missing = Capture(() => CarveCommand.Execute(input, output, false, null, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, missing.ExitCode);
        Assert.Contains($"Not found: {input}", missing.Output);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Writes a mixed source with independently known live, duplicate, silent and nested-payload boundaries.</summary>
    /// <param name="root">The test-owned source directory.</param>
    /// <returns>The complete OMT input path.</returns>
    private static string WriteMixedContainer(string root)
    {
        var duplicate = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        return WriteContainer(root,
            [(8, duplicate, true), (128, duplicate, false),
             (256, StreamingOmtCarverFixture.Wave([128, 128, 128, 128]), false),
             (384, StreamingOmtCarverFixture.Canvas(duplicate), false),
             (512, StreamingOmtCarverFixture.Shape(duplicate), false),
             (1024, StreamingOmtCarverFixture.Wave([9, 10, 11, 12]), false)]);
    }

    /// <summary>Creates one synthetic OMT source in the existing fixture's owned temporary directory.</summary>
    /// <param name="root">The test-owned source directory.</param>
    /// <param name="chunks">Explicit payload offsets, exact bytes and live-directory membership.</param>
    /// <returns>The complete OMT input path.</returns>
    private static string WriteContainer(string root, (int Offset, byte[] Bytes, bool Live)[] chunks)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "fixture.omt");
        File.WriteAllBytes(path, StreamingOmtCarverFixture.Container(chunks));
        return path;
    }

    /// <summary>Captures real CLI output and restores the process console on success or exception.</summary>
    /// <param name="execute">The synchronous command invocation.</param>
    /// <returns>The exit code and rendered plain text.</returns>
    private static (int ExitCode, string Output) Capture(Func<int> execute)
    {
        var previous = AnsiConsole.Console;
        using var writer = new StringWriter();
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer), Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        AnsiConsole.Console.Profile.Width = 512;
        try { return (execute(), writer.ToString()); }
        finally { AnsiConsole.Console = previous; }
    }
}
