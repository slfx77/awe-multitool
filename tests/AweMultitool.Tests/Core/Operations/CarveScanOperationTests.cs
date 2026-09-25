using System.Buffers.Binary;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Archives;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks portable recovery filtering, retained source identity and scan-result ownership.</summary>
public sealed class CarveScanOperationTests
{
    /// <summary>Scanning keeps the established filter order and skip counts without publishing files.</summary>
    /// <param name="kind">The optional candidate-kind filter.</param>
    /// <param name="includeAll">Whether duplicate and silent candidates remain visible.</param>
    /// <param name="expectedCount">The independently expected number of visible candidates.</param>
    /// <param name="expectedDuplicates">The number of duplicates excluded after kind filtering.</param>
    /// <param name="expectedSilent">The number of nonduplicate silent candidates excluded.</param>
    [Theory]
    [InlineData(null, false, 3, 1, 1)]
    [InlineData(null, true, 5, 0, 0)]
    [InlineData(CarvedKind.Wave, false, 1, 1, 1)]
    [InlineData(CarvedKind.Wave, true, 3, 0, 0)]
    [InlineData(CarvedKind.Canvas, false, 1, 0, 0)]
    [InlineData(CarvedKind.Shape, false, 1, 0, 0)]
    public async Task FiltersPreserveCountsAndDoNotWrite(
        CarvedKind? kind, bool includeAll, int expectedCount, int expectedDuplicates, int expectedSilent)
    {
        using var directory = new ModelExportTestDirectory();
        var duplicate = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var bytes = StreamingOmtCarverFixture.Container(
            [(8, duplicate, true), (128, duplicate, false),
             (256, StreamingOmtCarverFixture.Wave([128, 128, 128, 128]), false),
             (384, StreamingOmtCarverFixture.Canvas(duplicate), false),
             (512, StreamingOmtCarverFixture.Shape(duplicate), false),
             (1024, StreamingOmtCarverFixture.Wave([9, 10, 11, 12]), false)]);
        var input = WriteSource(directory.Root, "fixture.omt", bytes);

        using var result = await new CarveScanOperation().ExecuteAsync(
            new CarveScanRequest(input, kind, includeAll), TestContext.Current.CancellationToken);

        Assert.Empty(result.Failures);
        var source = Assert.Single(result.Sources);
        Assert.Equal(input, source.SourcePath);
        Assert.Equal(expectedCount, source.Assets.Count);
        Assert.Equal(expectedDuplicates, source.DuplicateCount);
        Assert.Equal(expectedSilent, source.SilentCount);
        // Directory begins at 1088, after the header and the live wave ending at 56.
        Assert.Equal(1032L, source.OrphanedBytes);
        Assert.False(source.SourceHandle.IsClosed);
        if (kind is not null)
            Assert.All(source.Assets, asset => Assert.Equal(kind.Value, asset.Kind));
        if (!includeAll)
            Assert.All(source.Assets, asset => Assert.True(asset.IsUnique));
        else
        {
            Assert.Contains(source.Assets, asset => asset.Offset == 128 && asset.IsDuplicate);
            Assert.Contains(source.Assets, asset => asset.Offset == 256 && asset.IsSilent);
        }
        Assert.Equal(input, Assert.Single(Directory.GetFileSystemEntries(directory.Root)));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(input, TestContext.Current.CancellationToken));
    }

    /// <summary>A duplicate silent wave counts once and still leaves its source's scan metadata available.</summary>
    [Fact]
    public async Task FullyFilteredSourceRetainsMetadataWithoutDoubleCountingSilence()
    {
        using var directory = new ModelExportTestDirectory();
        var silent = StreamingOmtCarverFixture.Wave([128, 128, 128, 128]);
        var input = WriteSource(directory.Root, "silent.omt",
            StreamingOmtCarverFixture.Container([(8, silent, true), (128, silent, false)]));

        using var result = await new CarveScanOperation().ExecuteAsync(
            new CarveScanRequest(input), TestContext.Current.CancellationToken);

        Assert.Empty(result.Failures);
        var source = Assert.Single(result.Sources);
        Assert.Equal(input, source.SourcePath);
        Assert.Empty(source.Assets);
        Assert.Equal(1, source.DuplicateCount);
        Assert.Equal(0, source.SilentCount);
        Assert.Equal(136L, source.OrphanedBytes);
        Assert.Equal(input, Assert.Single(Directory.GetFileSystemEntries(directory.Root)));
    }

    /// <summary>Export uses the scanned file object even after its original pathname identifies different bytes.</summary>
    [Fact]
    public async Task RetainedHandleExportsOriginalOccurrenceAfterSourceRenameAndReplacement()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var original = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var replacement = StreamingOmtCarverFixture.Wave([9, 10, 11, 12]);
        var replacementContainer = StreamingOmtCarverFixture.Container([(128, replacement, false)]);
        var input = WriteSource(directory.Root, "fixture.omt",
            StreamingOmtCarverFixture.Container([(128, original, false)]));
        using var result = await new CarveScanOperation().ExecuteAsync(new CarveScanRequest(input), token);
        var source = Assert.Single(result.Sources);
        var asset = Assert.Single(source.Assets);
        var retainedPath = Path.Combine(directory.Root, "original.omt");
        File.Move(input, retainedPath);
        await File.WriteAllBytesAsync(input, replacementContainer, token);
        var output = Path.Combine(directory.Root, "output");

        var exported = await AweOperations.ExportCarvedAsync(
            new CarvedAssetExportRequest(source.SourceHandle, asset, output), token);

        Assert.True(exported);
        Assert.Equal(input, source.SourcePath);
        Assert.False(source.SourceHandle.IsClosed);
        Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(output, "wave_00000080.wav"), token));
        Assert.Equal(replacementContainer, await File.ReadAllBytesAsync(input, token));
        Assert.Single(Directory.GetFiles(output));
    }

    /// <summary>Both disposal forms close every retained container handle and allow repeated disposal.</summary>
    /// <param name="asynchronous">Whether to dispose through the asynchronous ownership contract.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposalClosesEveryRetainedSource(bool asynchronous)
    {
        using var directory = new ModelExportTestDirectory();
        var bytes = StreamingOmtCarverFixture.Container([(128, StreamingOmtCarverFixture.Wave([1, 2, 3, 4]), false)]);
        WriteSource(directory.Root, "first.omt", bytes);
        WriteSource(Path.Combine(directory.Root, "nested"), "second.omt", bytes);
        using var result = await new CarveScanOperation().ExecuteAsync(
            new CarveScanRequest(directory.Root), TestContext.Current.CancellationToken);
        Assert.Empty(result.Failures);
        Assert.Equal(2, result.Sources.Count);
        var handles = result.Sources.Select(source => source.SourceHandle).ToArray();
        Assert.All(handles, handle => Assert.False(handle.IsClosed));

        if (asynchronous)
        {
            await result.DisposeAsync();
            await result.DisposeAsync();
        }
        else
        {
            ((IDisposable)result).Dispose();
            ((IDisposable)result).Dispose();
        }

        Assert.All(handles, handle => Assert.True(handle.IsClosed));
    }

    /// <summary>A malformed container is reported while a recursive valid source remains usable and unrelated files are skipped.</summary>
    [Fact]
    public async Task DirectoryFailurePreservesSuccessfulSourcesAndSkipsNonOmtFiles()
    {
        using var directory = new ModelExportTestDirectory();
        var malformed = new byte[8];
        "0MF2"u8.CopyTo(malformed);
        BinaryPrimitives.WriteInt32BigEndian(malformed.AsSpan(4), int.MaxValue);
        var broken = WriteSource(directory.Root, "broken.omt", malformed);
        WriteSource(directory.Root, "unrecognized.omt", [1, 2, 3]);
        WriteSource(directory.Root, "unrelated.txt", [4, 5, 6]);
        var wave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var valid = WriteSource(Path.Combine(directory.Root, "nested"), "valid.omt",
            StreamingOmtCarverFixture.Container([(128, wave, false)]));
        var existingPaths = Directory.GetFileSystemEntries(directory.Root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).ToArray();

        using var result = await new CarveScanOperation().ExecuteAsync(
            new CarveScanRequest(directory.Root), TestContext.Current.CancellationToken);

        var failure = Assert.Single(result.Failures);
        Assert.Equal(broken, failure.SourcePath);
        Assert.IsType<InvalidDataException>(failure.Error);
        Assert.Contains("outside the 8-byte file", failure.Error.Message);
        var source = Assert.Single(result.Sources);
        Assert.Equal(valid, source.SourcePath);
        var asset = Assert.Single(source.Assets);
        Assert.Equal(128, asset.Offset);
        Assert.Equal(wave.Length, asset.Length);
        Assert.False(source.SourceHandle.IsClosed);
        var actual = new byte[wave.Length];
        Assert.Equal(actual.Length, await RandomAccess.ReadAsync(source.SourceHandle, actual, asset.Offset,
            TestContext.Current.CancellationToken));
        Assert.Equal(wave, actual);
        Assert.Equal(existingPaths, Directory.GetFileSystemEntries(directory.Root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>Native recovery reports unsupported source data per container and releases its failed input handle.</summary>
    [Fact]
    public async Task UnsupportedSourceRetainsOtherFindingsAndClosesFailedHandle()
    {
        using var directory = new ModelExportTestDirectory();
        var unsupported = WriteSource(directory.Root, "unsupported.omt",
            StreamingOmtCarverFixture.Container([(8, StreamingOmtCarverFixture.Shape([], version: 3), false)]));
        var valid = WriteSource(directory.Root, "valid.omt",
            StreamingOmtCarverFixture.Container([(128, StreamingOmtCarverFixture.Wave([1, 2, 3, 4]), false)]));

        using var result = await AweOperations.ScanCarvedAsync(
            new CarveScanRequest(directory.Root), TestContext.Current.CancellationToken);

        var failure = Assert.Single(result.Failures);
        Assert.Equal(unsupported, failure.SourcePath);
        Assert.IsType<NotSupportedException>(failure.Error);
        Assert.Equal(valid, Assert.Single(result.Sources).SourcePath);
        using var exclusive = new FileStream(unsupported, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanRead);
    }

    /// <summary>Cancellation is observed before looking up even a nonexistent input or creating any files.</summary>
    [Fact]
    public async Task PreCancellationTakesPrecedenceOverInputLookup()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "missing.omt");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new CarveScanOperation().ExecuteAsync(new CarveScanRequest(input), cancellation.Token));

        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>A missing direct input provides its original path and creates no directory or output.</summary>
    [Fact]
    public async Task MissingInputHasClearRequestFailure()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "missing.omt");

        var error = await Assert.ThrowsAsync<FileNotFoundException>(() =>
            new CarveScanOperation().ExecuteAsync(new CarveScanRequest(input), TestContext.Current.CancellationToken));

        Assert.Equal(input, error.FileName);
        Assert.Contains("Recovery input was not found", error.Message);
        Assert.Contains(input, error.Message);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>An explicitly chosen unrelated file is rejected clearly instead of becoming a successful empty scan.</summary>
    [Fact]
    public async Task DirectNonOmtInputHasClearRequestFailure()
    {
        using var directory = new ModelExportTestDirectory();
        byte[] bytes = [1, 2, 3];
        var input = WriteSource(directory.Root, "unrecognized.omt", bytes);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            new CarveScanOperation().ExecuteAsync(new CarveScanRequest(input), TestContext.Current.CancellationToken));

        Assert.Contains("not an OMT container", error.Message);
        Assert.Contains(input, error.Message);
        Assert.Equal(input, Assert.Single(Directory.GetFileSystemEntries(directory.Root)));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(input, TestContext.Current.CancellationToken));
    }

    /// <summary>Writes a small independently encoded input inside the test-owned temporary directory.</summary>
    /// <param name="root">The fixture's owned directory or a child of it.</param>
    /// <param name="name">The leaf filename used to distinguish source outcomes.</param>
    /// <param name="bytes">The complete synthetic input, including deliberately invalid cases.</param>
    /// <returns>The absolute source path expected in the scan result.</returns>
    private static string WriteSource(string root, string name, byte[] bytes)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
