using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Audio;
using AweMultitool.Tests.Core.Formats.Canvas;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks bounded canvas export through the actual borrowed-stream and shared PNG publication boundary.</summary>
public sealed class TextureStreamExportTests
{
    /// <summary>A tiny canvas in a multi-GiB logical stream is decoded without reading or copying unrelated storage.</summary>
    [Fact]
    public void LogicalLargePayloadReadsOnlyCanvasBytesAndPreservesBorrowedCursor()
    {
        using var fixture = new OmtThumbnailFixture();
        const int origin = 17;
        using var stream = new GuardedWaveMetadataStream((long)int.MaxValue + 4096,
            (origin, fixture.Payload));
        stream.Position = origin;
        var output = Path.Combine(fixture.Root, "output");
        var expected = fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken);

        var result = TextureExportOperation.ExecutePayload(stream, "face", output,
            TestContext.Current.CancellationToken);

        Assert.Equal(expected.Rgba, result.Rgba);
        Assert.Equal(origin, stream.Position);
        Assert.False(stream.IsDisposed);
        Assert.InRange(stream.BytesRead, 1, 1024);
        Assert.InRange(stream.LargestRead, 1, 64);
        var destination = Path.Combine(output, "face.png");
        using var actual = Image.Load<Rgba32>(destination);
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);
        var pixels = new byte[expected.Rgba.Length];
        actual.CopyPixelDataTo(pixels);
        Assert.Equal(expected.Rgba, pixels);
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories)));
    }

    /// <summary>Cancellation before decoding or during partial pixel reads preserves the existing PNG and borrowed stream ownership.</summary>
    /// <param name="duringRead">Whether source progress cancels the operation instead of an already canceled token.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanceledStreamExportPreservesCompleteOutputAndRestoresSource(bool duringRead)
    {
        using var fixture = new OmtThumbnailFixture();
        const int origin = 17;
        using var stream = new GuardedWaveMetadataStream(origin + fixture.Payload.Length,
            (origin, fixture.Payload));
        stream.Position = origin;
        var output = Path.Combine(fixture.Root, "output");
        TextureExportOperation.ExecutePayload(fixture.Payload, "face", output);
        var destination = Path.Combine(output, "face.png");
        var previous = File.ReadAllBytes(destination);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (duringRead)
            stream.AfterRead = () =>
            {
                if (stream.Position >= origin + 40) cancellation.Cancel();
            };
        else
            cancellation.Cancel();

        var failure = Assert.ThrowsAny<OperationCanceledException>(() =>
            TextureExportOperation.ExecutePayload(stream, "face", output, cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(origin, stream.Position);
        Assert.False(stream.IsDisposed);
        if (duringRead) Assert.True(stream.BytesRead > 0);
        else Assert.Equal(0, stream.BytesRead);
        Assert.Equal(previous, File.ReadAllBytes(destination));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories)));
    }
}
