using System.Buffers.Binary;
using System.Text;
using AweMultitool.CLI;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.CLI;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks real scene files, source art, output pixels and selected/batch export policy through the common operation.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class SceneExportOperationTests : IDisposable
{
    private const int FirstBodyOffset = 260 + 4170;
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"AweMultitool.SceneExport.{Guid.NewGuid():N}");
    private readonly SceneEntry _entry;

    /// <summary>Creates a tiny generation-three room with two overlapping opaque layers and real PNG companion art.</summary>
    public SceneExportOperationTests()
    {
        var scenes = Path.Combine(_root, "Scenes");
        Directory.CreateDirectory(scenes);
        var path = Path.Combine(scenes, "room.sb4");
        File.WriteAllBytes(path, SceneBytes());
        ImageWriter.WritePng(Path.Combine(_root, "Elements", "low.png"), 2, 1, [255, 0, 0, 255, 255, 0, 0, 255]);
        ImageWriter.WritePng(Path.Combine(_root, "Elements", "high.png"), 2, 1, [0, 0, 255, 255, 0, 0, 255, 255]);
        _entry = new SceneEntry
        {
            Path = path,
            Stem = "room",
            RelativePath = Path.Combine("Scenes", "room.sb4"),
            Generation = SceneGeneration.Generation3
        };
    }

    /// <summary>GUI jobs and CLI rendering preserve the same actual depth behavior while retaining their respective relative paths.</summary>
    /// <param name="smallestInFront">The existing CLI depth option and equivalent compositor setting.</param>
    /// <returns>Completion after both paths produce and decode their real PNG output.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GuiAndCliPreserveDepthAndRelativeOutput(bool smallestInFront)
    {
        var token = TestContext.Current.CancellationToken;
        var options = new SceneCompositorOptions
        {
            DepthOrder = smallestInFront ? SceneDepthOrder.SmallestInFront : SceneDepthOrder.LargestInFront
        };
        var guiRoot = Path.Combine(_root, "gui");
        var destination = SceneExportOperation.GuiDestination(_root, guiRoot, _entry);
        Assert.Equal(Path.Combine(guiRoot, "Scenes", "room.png"), destination);
        Assert.True(await new SceneExportOperation().ExecuteAsync(
            new SceneExportRequest(_entry, _root, guiRoot, options, requireDrawableArt: true, useRelativeLayout: true), token));
        var cliRoot = Path.Combine(_root, "cli");

        Assert.Equal(0, SceneCommand.Execute(Path.Combine(_root, "Scenes"), null, null, null,
            cliRoot, smallestInFront, false, token));

        byte[] expected = smallestInFront
            ? [255, 0, 0, 255, 255, 0, 0, 255]
            : [0, 0, 255, 255, 0, 0, 255, 255];
        Assert.Equal(expected, Pixels(destination, 2, 1));
        Assert.Equal(expected, Pixels(Path.Combine(cliRoot, "room.png"), 2, 1));
        Assert.Single(Directory.GetFiles(guiRoot, "*", SearchOption.AllDirectories));
        Assert.Single(Directory.GetFiles(cliRoot, "*", SearchOption.AllDirectories));
    }

    /// <summary>A retained preview exports after its source disappears and cannot be changed by later mutable layer selections.</summary>
    /// <returns>Completion after the exported pixels prove reuse of the exact captured selected layer.</returns>
    [Fact]
    public async Task MatchingPreviewRetainsFrozenLayerSelection()
    {
        var token = TestContext.Current.CancellationToken;
        var offsets = new HashSet<int> { FirstBodyOffset };
        var options = new SceneCompositorOptions { IncludeBackground = false, IncludedBodyOffsets = offsets };
        var prepared = SceneComposition.Compose(_entry, _root, options, token);
        var destination = Path.Combine(_root, "selected.png");
        var request = new SceneExportRequest(_entry, _root, destination, options, prepared);
        offsets.Clear();
        File.Delete(_entry.Path);
        File.Delete(Path.Combine(_root, "Elements", "low.png"));

        Assert.True(await new SceneExportOperation().ExecuteAsync(request, token));

        Assert.Same(prepared, request.Prepared);
        Assert.Equal(FirstBodyOffset, Assert.Single(request.Options.IncludedBodyOffsets!));
        Assert.Equal(new byte[] { 255, 0, 0, 255, 255, 0, 0, 255 }, Pixels(destination, 2, 1));
    }

    /// <summary>A preview from different options, root or source occurrence cannot replace the requested source read.</summary>
    /// <param name="mismatch">The independent part of the captured preview identity to change.</param>
    /// <returns>Completion after source removal proves that mismatched prepared pixels were rejected.</returns>
    [Theory]
    [InlineData("options")]
    [InlineData("root")]
    [InlineData("occurrence")]
    public async Task MismatchedPreviewDoesNotMaskMissingSource(string mismatch)
    {
        var token = TestContext.Current.CancellationToken;
        var options = new SceneCompositorOptions();
        var prepared = SceneComposition.Compose(_entry, _root, options, token);
        var entry = mismatch == "occurrence" ? new SceneEntry
        {
            Path = _entry.Path,
            Stem = _entry.Stem,
            RelativePath = _entry.RelativePath,
            Generation = _entry.Generation
        } : _entry;
        var root = mismatch == "root" ? Path.Combine(_root, "other") : _root;
        if (mismatch == "options") options = options with { IncludeBackground = false };
        var destination = Path.Combine(_root, "unwritten.png");
        var request = new SceneExportRequest(entry, root, destination, options, prepared);
        File.Delete(_entry.Path);

        await Assert.ThrowsAsync<FileNotFoundException>(() => new SceneExportOperation().ExecuteAsync(request, token));

        Assert.Null(request.Prepared);
        Assert.False(File.Exists(destination));
    }

    /// <summary>Batch skips unresolved or malformed scenes, selected exports retain intentional transparency, and CLI parse failures remain failures.</summary>
    /// <returns>Completion after checking existing destination bytes and the distinct selected/batch/CLI outcomes.</returns>
    [Fact]
    public async Task SelectedTransparencyAndBatchFailureRulesRemainDistinct()
    {
        var token = TestContext.Current.CancellationToken;
        var options = new SceneCompositorOptions { IncludeBackground = false, IncludedBodyOffsets = new HashSet<int>() };
        var operation = new SceneExportOperation();
        var selected = Path.Combine(_root, "selected.png");
        Assert.True(await operation.ExecuteAsync(new SceneExportRequest(_entry, _root, selected, options), token));
        Assert.Equal(new byte[8], Pixels(selected, 2, 1));
        var batch = Path.Combine(_root, "batch.png");
        Assert.False(await operation.ExecuteAsync(new SceneExportRequest(_entry, _root, batch, options,
            requireDrawableArt: true, skipExpectedFailures: true), token));
        Assert.False(File.Exists(batch));
        byte[] existing = [0x51, 0x72, 0x93];
        await File.WriteAllBytesAsync(batch, existing, token);
        await File.WriteAllBytesAsync(_entry.Path, new byte[] { 1, 2, 3 }, token);

        Assert.False(await operation.ExecuteAsync(new SceneExportRequest(_entry, _root, batch,
            new SceneCompositorOptions(), requireDrawableArt: true, skipExpectedFailures: true), token));
        Assert.Equal(existing, await File.ReadAllBytesAsync(batch, token));
        await Assert.ThrowsAsync<InvalidDataException>(() => operation.ExecuteAsync(
            new SceneExportRequest(_entry, _root, batch, new SceneCompositorOptions()), token));
        Assert.Equal(existing, await File.ReadAllBytesAsync(batch, token));
        var cliRoot = Path.Combine(_root, "bad-cli");
        Assert.Equal(1, SceneCommand.Execute(_entry.Path, null, null, null, cliRoot, false, false, token));
        Assert.False(Directory.Exists(cliRoot));
    }

    /// <summary>Final publication failure preserves selected, batch and CLI outcomes without taking a borrowed preview's source.</summary>
    /// <param name="usePrepared">Whether the operation borrows a retained preview or owns a newly composed document.</param>
    /// <returns>Completion after staged-file cleanup, unchanged destination content and source ownership are checked.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublicationFailurePreservesPoliciesAndDocumentOwnership(bool usePrepared)
    {
        var token = TestContext.Current.CancellationToken;
        var options = new SceneCompositorOptions();
        var prepared = usePrepared ? SceneComposition.Compose(_entry, _root, options, token) : null;
        await using var previewOwner = prepared?.Document;
        var output = Path.Combine(_root, "blocked-output");
        var destination = Path.Combine(output, "room.png");
        Directory.CreateDirectory(destination);
        var existing = Path.Combine(destination, "keep.txt");
        await File.WriteAllTextAsync(existing, "keep", token);
        var operation = new SceneExportOperation();

        var error = await Record.ExceptionAsync(() => operation.ExecuteAsync(
            new SceneExportRequest(_entry, _root, destination, options, prepared), token));
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.False(await operation.ExecuteAsync(new SceneExportRequest(_entry, _root, destination, options,
            prepared, skipExpectedFailures: true), token));
        var cliError = Record.Exception(() =>
            SceneCommand.Execute(_entry.Path, null, null, null, output, false, false, token));
        Assert.True(cliError is IOException or UnauthorizedAccessException, cliError?.ToString());

        Assert.Equal("keep", await File.ReadAllTextAsync(existing, token));
        Assert.Equal(destination, Assert.Single(Directory.GetFileSystemEntries(output)));
        Assert.Equal(existing, Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories)));
        if (prepared is not null)
        {
            await using var data = prepared.Document.Records[0].OpenDataRead(token);
            Assert.NotEqual(-1, data.ReadByte());
        }
        else
        {
            await using var exclusive = File.Open(_entry.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(exclusive.Length > 0);
        }
    }

    /// <summary>Cancellation before admission produces no file; cancellation after a write retains its counted output.</summary>
    /// <returns>Completion after both cancellation paths settle through the real operation and shared owned job.</returns>
    [Fact]
    public async Task CancellationRetainsCompletedOutputWithoutStartingTheNextScene()
    {
        var token = TestContext.Current.CancellationToken;
        var operation = new SceneExportOperation();
        var first = new SceneExportRequest(_entry, _root, Path.Combine(_root, "first.png"), new SceneCompositorOptions());
        var second = new SceneExportRequest(_entry, _root, Path.Combine(_root, "second.png"), new SceneCompositorOptions());
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(first, canceled.Token));
        Assert.False(File.Exists(first.Destination));
        await using var job = new OwnedSequentialJob<SceneExportRequest, bool>(operation);

        var result = await job.RunAsync(new SequentialOperationRequest<SceneExportRequest, bool>(
            [first, second], completed: _ => job.Cancel()), cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Canceled, result.Outcome);
        Assert.True(Assert.Single(result.Results).Result);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 0, 255, 255 }, Pixels(first.Destination, 2, 1));
        Assert.False(File.Exists(second.Destination));
    }

    /// <summary>Builds the existing generation-three camera/body framing with two independently addressable art placements.</summary>
    /// <returns>A complete small scene with valid v31 bodies and the required DONE terminator.</returns>
    private static byte[] SceneBytes()
    {
        const int bodyLength = 1134;
        var bytes = new byte[FirstBodyOffset + 2 * bodyLength + 4];
        "NECS"u8.CopyTo(bytes);
        "Scenes\\room.sb4"u8.CopyTo(bytes.AsSpan(4));
        "RMAC"u8.CopyTo(bytes.AsSpan(260));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(264), 20);
        for (var i = 0; i < 2; i++)
        {
            var offset = FirstBodyOffset + i * bodyLength;
            "BOD2"u8.CopyTo(bytes.AsSpan(offset));
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 4), 31);
            Encoding.ASCII.GetBytes(i == 0 ? "Elements\\low.png" : "Elements\\high.png", bytes.AsSpan(offset + 6));
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(offset + 534), i);
        }
        "ENOD"u8.CopyTo(bytes.AsSpan(bytes.Length - 4));
        return bytes;
    }

    /// <summary>Decodes actual exported PNGs and checks dimensions before returning their uncompressed pixels.</summary>
    /// <param name="path">The expected output file.</param>
    /// <param name="width">The canonical room width.</param>
    /// <param name="height">The canonical room height.</param>
    /// <returns>The complete decoded RGBA pixel bytes.</returns>
    private static byte[] Pixels(string path, int width, int height)
    {
        using var image = Image.Load<Rgba32>(path);
        Assert.Equal((width, height), (image.Width, image.Height));
        var pixels = new byte[width * height * 4];
        image.CopyPixelDataTo(pixels);
        return pixels;
    }

    /// <summary>Removes only this instance's temporary scene/art/output files after its asynchronous work has settled.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
