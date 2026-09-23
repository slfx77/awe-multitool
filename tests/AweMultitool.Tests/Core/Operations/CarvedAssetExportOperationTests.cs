using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Archives;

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
            Kind = CarvedKind.Wave, Origin = CarvedOrigin.UnreferencedGap,
            Offset = 128, Length = wave.Length, Description = "fixture sound"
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
}
