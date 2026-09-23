using System.Buffers.Binary;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.CLI;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks actual grid PNGs, unchanged CLI paths and the GUI's partial-failure/cancellation policy.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class Gen4GridExportOperationTests : IDisposable
{
    private static readonly byte[] InvalidLevel = [1, 2, 3];
    private static readonly bool[] ExpectedPartialResults = [false, false, false, true];
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"AweMultitool.GridExport.{Guid.NewGuid():N}");

    /// <summary>Creates this test instance's independent source and output directory.</summary>
    public Gen4GridExportOperationTests() => Directory.CreateDirectory(_root);

    /// <summary>The real entity command and GUI operation preserve the same unflipped raster and their existing path layouts.</summary>
    /// <param name="directoryInput">Whether the CLI retains nested names or uses the direct input's filename.</param>
    /// <returns>Completion after both output trees and decoded raster bytes are checked.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CliAndGuiPreserveRasterAndOutputNames(bool directoryInput)
    {
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(_root, "input");
        var source = Path.Combine(input, "area", "Levelfile", "room");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        var bytes = LevelBytes();
        Assert.True(LevelFile.IsLevelFile(bytes));
        await File.WriteAllBytesAsync(source, bytes, token);
        var gui = Path.Combine(_root, "gui");
        var cli = Path.Combine(_root, "cli");
        var relative = Path.GetRelativePath(input, source);

        Assert.True(await new Gen4GridExportOperation().ExecuteAsync(new(source, gui, relative), token));
        Assert.Equal(0, EntityCommand.Execute(directoryInput ? input : source, null, null, cli, false, token));

        AssertRaster(Path.Combine(gui, Path.ChangeExtension(relative, ".png")));
        AssertRaster(Path.Combine(cli, directoryInput ? Path.ChangeExtension(relative, ".png") : "room.png"));
        Assert.Single(Directory.GetFiles(gui, "*", SearchOption.AllDirectories));
        Assert.Single(Directory.GetFiles(cli, "*", SearchOption.AllDirectories));
        Assert.Equal(1, EntityCommand.Execute(Path.Combine(input, "missing"), null, null, null, false, token));
    }

    /// <summary>Missing, malformed and unmarked GUI inputs return false without discarding a later successful export.</summary>
    /// <returns>Completion after ordered per-item results and the sole written raster are checked.</returns>
    [Fact]
    public async Task ExpectedFailuresPreserveLaterSuccessfulGrid()
    {
        var token = TestContext.Current.CancellationToken;
        var invalid = Path.Combine(_root, "invalid");
        var empty = Path.Combine(_root, "empty");
        var valid = Path.Combine(_root, "valid");
        await File.WriteAllBytesAsync(invalid, InvalidLevel, token);
        await File.WriteAllBytesAsync(empty, LevelBytes(marked: false), token);
        await File.WriteAllBytesAsync(valid, LevelBytes(), token);
        var output = Path.Combine(_root, "output");
        await using var job = new OwnedSequentialJob<Gen4GridExportRequest, bool>(new Gen4GridExportOperation());
        var result = await job.RunAsync(new SequentialOperationRequest<Gen4GridExportRequest, bool>(
            [new(Path.Combine(_root, "missing"), output, "missing"), new(invalid, output, "invalid"),
             new(empty, output, "empty"), new(valid, output, "valid")]), cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Equal(ExpectedPartialResults, result.Results.Select(item => item.Result));
        AssertRaster(Path.Combine(output, "valid.png"));
        Assert.Single(Directory.GetFiles(output));
    }

    /// <summary>The GUI keeps its false result while a prepared CLI write propagates failures before encoding or at publication.</summary>
    /// <param name="blockPublication">Whether a directory occupies the final filename instead of a file blocking its parent.</param>
    /// <returns>Completion after both policies preserve existing content and leave no staged output.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparedAndFileRequestsKeepTheirWriteFailurePolicies(bool blockPublication)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = LevelBytes();
        var source = Path.Combine(_root, "source");
        var blocked = Path.Combine(_root, "blocked");
        var destination = Path.Combine(blocked, "room.png");
        var existing = blockPublication ? Path.Combine(destination, "keep.txt") : blocked;
        if (blockPublication) Directory.CreateDirectory(destination);
        await File.WriteAllBytesAsync(source, bytes, token);
        await File.WriteAllTextAsync(existing, "keep", token);
        Assert.False(await new Gen4GridExportOperation().ExecuteAsync(new(source, blocked, "room"), token));
        var error = Record.Exception(() => Gen4GridExportOperation.Execute(
            new(LevelFile.Parse(bytes, "room"), destination), token));
        if (blockPublication)
        {
            Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
            Assert.Equal(destination, Assert.Single(Directory.GetFileSystemEntries(blocked)));
            Assert.Equal(existing, Assert.Single(Directory.GetFiles(blocked, "*", SearchOption.AllDirectories)));
        }
        else Assert.IsType<IOException>(error);
        Assert.Equal("keep", await File.ReadAllTextAsync(existing, token));
    }

    /// <summary>Pre-canceled work creates no output and a cancellation after the first write retains that confirmed result.</summary>
    /// <returns>Completion after both explicit cancellation boundaries and their output files are checked.</returns>
    [Fact]
    public async Task CancellationPreservesConfirmedWrites()
    {
        var token = TestContext.Current.CancellationToken;
        var source = Path.Combine(_root, "source");
        await File.WriteAllBytesAsync(source, LevelBytes(), token);
        var rejectedOutput = Path.Combine(_root, "rejected");
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        var operation = new Gen4GridExportOperation();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            operation.ExecuteAsync(new(source, rejectedOutput, "room"), canceled.Token));
        Assert.False(Directory.Exists(rejectedOutput));

        var output = Path.Combine(_root, "confirmed");
        await using var job = new OwnedSequentialJob<Gen4GridExportRequest, bool>(operation);
        var result = await job.RunAsync(new SequentialOperationRequest<Gen4GridExportRequest, bool>(
            [new(source, output, "first"), new(source, output, "second")], completed: _ => job.Cancel()),
            cancellationToken: token);
        Assert.Equal(OperationJobOutcome.Canceled, result.Outcome);
        Assert.True(Assert.Single(result.Results).Result);
        AssertRaster(Path.Combine(output, "first.png"));
        Assert.False(File.Exists(Path.Combine(output, "second.png")));
    }

    /// <summary>Builds a complete one-object level admitted by CLI sniffing, with three independently specified nonzero cells.</summary>
    /// <param name="marked">Whether the grid contains the three categorical values.</param>
    /// <returns>Header, one zero-tail particle object, trailer and the exact fixed-size grid.</returns>
    private static byte[] LevelBytes(bool marked = true)
    {
        const int objectOffset = 40;
        const int objectPrefixLength = 174;
        const int gridOffset = objectOffset + objectPrefixLength + 1;
        var bytes = new byte[gridOffset + LevelDocument.WalkGridBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, LevelDocument.FormatVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(36), 1);
        "PART"u8.CopyTo(bytes.AsSpan(objectOffset));
        "CGAMEOBJECT_C3DPARTICLES"u8.CopyTo(bytes.AsSpan(objectOffset + 4));
        "fixture"u8.CopyTo(bytes.AsSpan(objectOffset + 4 + 128));
        bytes[gridOffset - 1] = 1;
        if (marked)
        {
            bytes[gridOffset + 4 * 512 + 3] = 1;
            bytes[gridOffset + 4 * 512 + 4] = 4;
            bytes[gridOffset + 8 * 512 + 7] = 255;
        }
        return bytes;
    }

    /// <summary>Checks every decoded RGBA byte against independently specified orientation, palette and transparency.</summary>
    /// <param name="path">The actual PNG produced by a GUI or CLI operation.</param>
    private static void AssertRaster(string path)
    {
        using var image = Image.Load<Rgba32>(path);
        Assert.Equal(512, image.Width);
        Assert.Equal(512, image.Height);
        var actual = new byte[512 * 512 * 4];
        image.CopyPixelDataTo(actual);
        var expected = new byte[actual.Length];
        new byte[] { 0x4c, 0xaf, 0x50, 0xff }.CopyTo(expected, (4 * 512 + 3) * 4);
        new byte[] { 0x21, 0x96, 0xf3, 0xff }.CopyTo(expected, (4 * 512 + 4) * 4);
        new byte[] { 0x9c, 0x27, 0xb0, 0xff }.CopyTo(expected, (8 * 512 + 7) * 4);
        Assert.Equal(expected, actual);
    }

    /// <summary>Removes this instance's fixture and outputs after awaited jobs have drained.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
