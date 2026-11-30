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

    /// <summary>Nested containers cannot overwrite each other's same-offset findings, including portable case-only stem collisions.</summary>
    /// <param name="caseOnly">Whether the second source stem differs only by letter case.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectoryRecoverySeparatesCollidingSourceStems(bool caseOnly)
    {
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var output = Path.Combine(directory.Root, "output");
        var firstWave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var secondWave = StreamingOmtCarverFixture.Wave([9, 10, 11, 12, 13, 14]);
        var firstPath = WriteWaveContainer(input, Path.Combine("a", "bank.omt"), firstWave);
        var secondPath = WriteWaveContainer(input, Path.Combine("b", caseOnly ? "Bank.omt" : "bank.omt"), secondWave);
        var payloads = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [firstPath] = firstWave,
            [secondPath] = secondWave
        };
        var files = Directory.GetFiles(input, "*.omt", SearchOption.AllDirectories);
        Assert.Equal(2, files.Length);

        var result = Capture(() => CarveCommand.Execute(input, output, false, CarvedKind.Wave, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Recovered 2 unique asset(s) — 2 wave", result.Output);
        var firstDestination = Path.Combine(output, Path.GetFileNameWithoutExtension(files[0]), "wave_00000080.wav");
        var secondDestination = Path.Combine(output, Path.GetFileNameWithoutExtension(files[1]) + "~2", "wave_00000080.wav");
        Assert.Equal(payloads[files[0]], File.ReadAllBytes(firstDestination));
        Assert.Equal(payloads[files[1]], File.ReadAllBytes(secondDestination));
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        var firstReport = result.Output.IndexOf($"{payloads[files[0]].Length} bytes, gap", StringComparison.Ordinal);
        var secondReport = result.Output.IndexOf($"{payloads[files[1]].Length} bytes, gap", StringComparison.Ordinal);
        Assert.True(firstReport >= 0 && secondReport > firstReport, result.Output);
        Assert.False(Directory.Exists(Path.Combine(output, "a")));
        Assert.False(Directory.Exists(Path.Combine(output, "b")));
    }

    /// <summary>Generated duplicate suffixes reserve every original source stem so an authored bank~2 folder retains its own bytes.</summary>
    [Fact]
    public void DirectoryRecoveryReservesOriginalSuffixedStems()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var output = Path.Combine(directory.Root, "output");
        var firstWave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var secondWave = StreamingOmtCarverFixture.Wave([5, 6, 7, 8]);
        var reservedWave = StreamingOmtCarverFixture.Wave([9, 10, 11, 12]);
        var firstPath = WriteWaveContainer(input, Path.Combine("a", "bank.omt"), firstWave);
        var secondPath = WriteWaveContainer(input, Path.Combine("b", "bank.omt"), secondWave);
        var reservedPath = WriteWaveContainer(input, Path.Combine("c", "bank~2.omt"), reservedWave);
        var payloads = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [firstPath] = firstWave,
            [secondPath] = secondWave,
            [reservedPath] = reservedWave
        };
        var files = Directory.GetFiles(input, "*.omt", SearchOption.AllDirectories);
        var colliding = files.Where(path => Path.GetFileNameWithoutExtension(path) == "bank").ToArray();
        Assert.Equal(2, colliding.Length);

        var result = Capture(() => CarveCommand.Execute(input, output, false, CarvedKind.Wave, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Recovered 3 unique asset(s) — 3 wave", result.Output);
        Assert.Equal(payloads[colliding[0]], File.ReadAllBytes(Path.Combine(output, "bank", "wave_00000080.wav")));
        Assert.Equal(payloads[colliding[1]], File.ReadAllBytes(Path.Combine(output, "bank~3", "wave_00000080.wav")));
        Assert.Equal(reservedWave, File.ReadAllBytes(Path.Combine(output, "bank~2", "wave_00000080.wav")));
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Listing both colliding original inputs still reports both findings without creating planned output folders.</summary>
    [Fact]
    public void DuplicateSourceListingDoesNotCreateOutput()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var output = Path.Combine(directory.Root, "uncreated-output");
        WriteWaveContainer(input, Path.Combine("a", "bank.omt"), StreamingOmtCarverFixture.Wave([1, 2, 3, 4]));
        WriteWaveContainer(input, Path.Combine("b", "bank.omt"), StreamingOmtCarverFixture.Wave([5, 6, 7, 8]));

        var result = Capture(() => CarveCommand.Execute(input, output, true, CarvedKind.Wave, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Recovered 2 unique asset(s) — 2 wave", result.Output);
        Assert.False(Directory.Exists(output));
        Assert.DoesNotContain("Written to", result.Output);
        Assert.Equal(2, Directory.GetFiles(input, "*.omt", SearchOption.AllDirectories).Length);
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

    /// <summary>Writes one distinct same-offset recovered sound under an independently authored relative container name.</summary>
    /// <param name="root">The fixture-owned recursive input root.</param>
    /// <param name="relativePath">The nested original filename whose stem participates in output planning.</param>
    /// <param name="wave">The complete WAVE bytes expected unchanged in the destination.</param>
    /// <returns>The exact input path, suitable for matching the command's directory enumeration.</returns>
    private static string WriteWaveContainer(string root, string relativePath, byte[] wave)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, StreamingOmtCarverFixture.Container([(128, wave, false)]));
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
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        AnsiConsole.Console.Profile.Width = 512;
        try { return (execute(), writer.ToString()); }
        finally { AnsiConsole.Console = previous; }
    }
}
