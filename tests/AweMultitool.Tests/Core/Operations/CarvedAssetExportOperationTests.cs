using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Archives;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks source ownership through the registered recovered-asset export operation.</summary>
public sealed class CarvedAssetExportOperationTests
{
    /// <summary>Raw publication copies only the captured occurrence and leaves the owner's handle and cursor usable.</summary>
    [Fact]
    public async Task RawExportLeavesBorrowedHandleOpenAndOwnerPositionUnchanged()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var wave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var input = Path.Combine(directory.Root, "fixture.omt");
        await File.WriteAllBytesAsync(input, StreamingOmtCarverFixture.Container([(128, wave, false)]),
            TestContext.Current.CancellationToken);
        using var source = File.OpenRead(input);
        source.Position = 7;
        var handle = source.SafeFileHandle;
        var output = Path.Combine(directory.Root, "output");
        var asset = new CarvedAsset
        {
            Kind = CarvedKind.Wave,
            Origin = CarvedOrigin.UnreferencedGap,
            Offset = 128,
            Length = wave.Length,
            Description = "fixture sound"
        };

        var success = await AweOperations.ExportCarvedAsync(
            new CarvedAssetExportRequest(handle, asset, output), TestContext.Current.CancellationToken);

        Assert.True(success);
        Assert.False(handle.IsClosed);
        Assert.Equal(7, source.Position);
        Assert.NotEqual(-1, source.ReadByte());
        Assert.Equal(8, source.Position);
        Assert.Equal(wave, await File.ReadAllBytesAsync(Path.Combine(output, "wave_00000080.wav"),
            TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(output));
    }

    /// <summary>A malformed captured canvas remains one failed occurrence between two exact raw publications.</summary>
    [Fact]
    public async Task CommandBatchRetainsOrderedFailuresAndBorrowedSource()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var first = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var last = StreamingOmtCarverFixture.Wave([5, 6, 7, 8]);
        var input = Path.Combine(directory.Root, "fixture.omt");
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(input, StreamingOmtCarverFixture.Container(
            [(128, first, false), (256, "oops"u8.ToArray(), false), (384, last, false)]), token);
        using var source = File.OpenRead(input);
        source.Position = 7;
        var output = Path.Combine(directory.Root, "output");
        CarvedAssetExportRequest[] items =
        [
            new(source.SafeFileHandle, Asset(128, first.Length), output),
            new(source.SafeFileHandle, Asset(256, 4, CarvedKind.Canvas), output),
            new(source.SafeFileHandle, Asset(384, last.Length), output)
        ];
        var events = new List<string>();
        var observed = new List<SequentialOperationItemResult<CarvedAssetExportRequest, OperationAttempt<bool>>>();
        var plan = new SequentialOperationRequest<CarvedAssetExportRequest, OperationAttempt<bool>>(items,
            starting: (index, _) => events.Add($"start:{index}"), completed: item =>
            {
                events.Add($"done:{item.Index}");
                observed.Add(item);
            });

        var results = await CarvedAssetExportOperation.CreateCommandLineBatch().ExecuteAsync(plan, token);

        Assert.Equal("start:0,done:0,start:1,done:1,start:2,done:2", string.Join(',', events));
        Assert.Equal(results, observed);
        Assert.Equal(3, results.Count);
        for (var index = 0; index < items.Length; index++)
        {
            Assert.Equal(index, results[index].Index);
            Assert.Same(items[index], results[index].Input);
        }
        Assert.True(results[0].Result.Value);
        Assert.True(results[2].Result.Value);
        Assert.False(results[1].Result.IsSuccess);
        Assert.Contains("expected an 'OmCv' or 'OmMC' canvas", Assert.IsType<InvalidDataException>(results[1].Result.Failure).Message);
        Assert.Equal(first, await File.ReadAllBytesAsync(Path.Combine(output, "wave_00000080.wav"), token));
        Assert.Equal(last, await File.ReadAllBytesAsync(Path.Combine(output, "wave_00000180.wav"), token));
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        Assert.False(source.SafeFileHandle.IsClosed);
        Assert.Equal(7, source.Position);
        Assert.NotEqual(-1, source.ReadByte());
    }

    /// <summary>Cancellation after a confirmed write is terminal even on the final item, retaining that file and its source owner.</summary>
    /// <param name="itemCount">One for final-item cancellation or two to prove the next occurrence never starts.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CommandBatchCancellationRetainsPublishedFileWithoutContinuing(int itemCount)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var wave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var input = Path.Combine(directory.Root, "fixture.omt");
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(input, StreamingOmtCarverFixture.Container(
            [(128, wave, false), (256, wave, false)]), token);
        using var source = File.OpenRead(input);
        source.Position = 7;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var output = Path.Combine(directory.Root, "output");
        var items = Enumerable.Range(1, itemCount).Select(index =>
            new CarvedAssetExportRequest(source.SafeFileHandle, Asset(index * 128, wave.Length), output));
        var started = 0;
        var completed = 0;
        var plan = new SequentialOperationRequest<CarvedAssetExportRequest, OperationAttempt<bool>>(items,
            starting: (_, _) => started++, completed: item =>
            {
                Assert.True(item.Result.Value);
                completed++;
                cancellation.Cancel();
            });

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CarvedAssetExportOperation.CreateCommandLineBatch().ExecuteAsync(plan, cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(1, started);
        Assert.Equal(1, completed);
        Assert.Equal(wave, await File.ReadAllBytesAsync(Path.Combine(output, "wave_00000080.wav"), token));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
        Assert.False(File.Exists(Path.Combine(output, "wave_00000100.wav")));
        Assert.False(source.SafeFileHandle.IsClosed);
        Assert.Equal(7, source.Position);
    }

    /// <summary>Creates an exact captured extent without rescanning or changing its borrowed source identity.</summary>
    /// <param name="offset">The absolute occurrence offset.</param>
    /// <param name="length">The original payload length.</param>
    /// <param name="kind">The export dispatch kind, including intentionally malformed canvas evidence.</param>
    /// <returns>A captured occurrence for the operation under test.</returns>
    private static CarvedAsset Asset(int offset, int length, CarvedKind kind = CarvedKind.Wave) => new()
    {
        Kind = kind,
        Origin = CarvedOrigin.UnreferencedGap,
        Offset = offset,
        Length = length,
        Description = "fixture occurrence"
    };
}
