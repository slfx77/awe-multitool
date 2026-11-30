// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Scene;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks GUI scene metadata jobs against the CLI serializer, retained sources and existing PNG defaults.</summary>
public sealed class SceneMetadataJobTests
{
    /// <summary>Metadata uses the CLI's file name and exact bytes without opening missing art or borrowing preview records.</summary>
    /// <param name="asJson">Whether to compare JSON instead of decoded text.</param>
    /// <returns>Completion after matching bytes and exclusive source access prove output and source retirement.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MetadataMatchesCliSerializerWithoutArtOrPreviewOwnership(bool asJson)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var entry = CreateEntry(directory.Root);
        var format = asJson ? SceneExportFormat.Json : SceneExportFormat.Text;
        var expectedPath = Path.Combine(directory.Root, "cli-metadata");
        using (var document = SceneFile.OpenFile(entry.Path, Path.GetFileName(entry.Path), token))
        {
            Assert.True(SceneRecordExportOperation.Execute(new SceneRecordExportRequest(document, expectedPath, asJson), token));
        }

        var options = new SceneCompositorOptions();
        using var previewDocument = SceneFile.Parse(SceneFileSourceFixture.Create("generation2"), "unrelated preview name", TestContext.Current.CancellationToken);
        var preview = new SceneRender(entry, directory.Root, previewDocument,
            new SceneComposite { Image = new CanvasImage(1, 1, 32, [255, 0, 0, 255]), Placements = [], HasBackground = true },
            [], 0, options);
        var outputRoot = Path.Combine(directory.Root, "gui");
        var request = new SceneExportRequest(entry, directory.Root, outputRoot, options, preview,
            requireDrawableArt: true, skipExpectedFailures: true, useRelativeLayout: true, format: format);
        Assert.Null(request.Prepared);
        await previewDocument.DisposeAsync();
        Assert.False(File.Exists(entry.ArtContainer));
        await using var job = new OwnedSequentialJob<SceneExportRequest, bool>(new SceneExportOperation());

        var result = await job.RunAsync(new SequentialOperationRequest<SceneExportRequest, bool>([request]), cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Null(result.ExecutionFailure);
        Assert.True(Assert.Single(result.Results).Result);
        var actualPath = SceneExportOperation.GuiDestination(directory.Root, outputRoot, entry, format);
        Assert.Equal(await File.ReadAllBytesAsync(expectedPath, token), await File.ReadAllBytesAsync(actualPath, token));
        Assert.Equal(actualPath, Assert.Single(Directory.GetFiles(outputRoot, "*", SearchOption.AllDirectories)));
        AssertSourceClosed(entry.Path);
    }

    /// <summary>Raw metadata failures propagate despite legacy PNG skip flags, leaving successful and existing output intact.</summary>
    /// <param name="asJson">Whether the job writes JSON or decoded text.</param>
    /// <returns>Completion after the original output failure, preserved files and source retirement are checked.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MetadataFailurePropagatesInsteadOfBecomingSilentSkip(bool asJson)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var entry = CreateEntry(directory.Root);
        var format = asJson ? SceneExportFormat.Json : SceneExportFormat.Text;
        var first = new SceneExportRequest(entry, directory.Root, Path.Combine(directory.Root, "first"),
            new SceneCompositorOptions(), requireDrawableArt: true, skipExpectedFailures: true, format: format);
        var blocked = Path.Combine(directory.Root, "blocked");
        Directory.CreateDirectory(blocked);
        var keep = Path.Combine(blocked, "keep.txt");
        await File.WriteAllTextAsync(keep, "keep", token);
        var second = new SceneExportRequest(entry, directory.Root, blocked, new SceneCompositorOptions(),
            requireDrawableArt: true, skipExpectedFailures: true, format: format);
        var operation = new SceneExportOperation();

        Assert.True(await operation.ExecuteAsync(first, token));
        var error = await Record.ExceptionAsync(() => operation.ExecuteAsync(second, token));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.True(new FileInfo(first.Destination).Length > 0);
        Assert.Equal("keep", await File.ReadAllTextAsync(keep, token));
        Assert.Empty(Directory.GetFiles(directory.Root, ".multitool-export-*.tmp", SearchOption.AllDirectories));
        AssertSourceClosed(entry.Path);
    }

    /// <summary>The shared recovery policy retains a failed scene attempt while allowing following metadata to commit.</summary>
    /// <returns>Completion after ordered input identity, original failure and both successful publications are checked.</returns>
    [Fact]
    public async Task RecoverableMetadataBatchKeepsSuccessesBeforeAndAfterFailure()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var entry = CreateEntry(directory.Root);
        var missing = new SceneEntry
        {
            Path = Path.Combine(directory.Root, "missing.scn"),
            Stem = "missing",
            RelativePath = "missing.scn",
            Generation = SceneGeneration.Generation2
        };
        SceneExportRequest[] requests =
        [
            new(entry, directory.Root, Path.Combine(directory.Root, "first.json"), new SceneCompositorOptions(),
                requireDrawableArt: true, skipExpectedFailures: true, format: SceneExportFormat.Json),
            new(missing, directory.Root, Path.Combine(directory.Root, "failed.txt"), new SceneCompositorOptions(),
                requireDrawableArt: true, skipExpectedFailures: true, format: SceneExportFormat.Text),
            new(entry, directory.Root, Path.Combine(directory.Root, "last.txt"), new SceneCompositorOptions(),
                requireDrawableArt: true, skipExpectedFailures: true, format: SceneExportFormat.Text)
        ];
        Exception? observedFailure = null;
        var operation = new RecoverableOperation<SceneExportRequest, bool>(new SceneExportOperation(), error =>
        {
            observedFailure = error;
            return error is IOException or UnauthorizedAccessException or InvalidDataException;
        });
        await using var job = new OwnedSequentialJob<SceneExportRequest, OperationAttempt<bool>>(operation);

        var result = await job.RunAsync(new SequentialOperationRequest<SceneExportRequest, OperationAttempt<bool>>(requests),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Null(result.ExecutionFailure);
        Assert.Equal(3, result.Results.Count);
        for (var index = 0; index < requests.Length; index++)
            Assert.Same(requests[index], result.Results[index].Input);
        Assert.True(result.Results[0].Result.IsSuccess);
        Assert.True(result.Results[0].Result.Value);
        Assert.Null(result.Results[0].Result.Failure);
        Assert.False(result.Results[1].Result.IsSuccess);
        Assert.Same(observedFailure, result.Results[1].Result.Failure);
        Assert.Equal(missing.Path, Assert.IsType<FileNotFoundException>(result.Results[1].Result.Failure).FileName);
        Assert.True(result.Results[2].Result.IsSuccess);
        Assert.True(result.Results[2].Result.Value);
        Assert.Null(result.Results[2].Result.Failure);
        using var json = System.Text.Json.JsonDocument.Parse(await File.ReadAllBytesAsync(requests[0].Destination, token));
        Assert.Equal("room.scn", json.RootElement.GetProperty("name").GetString());
        Assert.StartsWith("# room.scn generation 2", await File.ReadAllTextAsync(requests[2].Destination, token), StringComparison.Ordinal);
        Assert.False(File.Exists(requests[1].Destination));
        AssertSourceClosed(entry.Path);
    }

    /// <summary>Malformed scene data is not hidden by PNG's expected-failure skip policy.</summary>
    /// <returns>Completion after no output is published and the failed parse releases its source.</returns>
    [Fact]
    public async Task MalformedMetadataInputPropagatesAndClosesSource()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var entry = CreateEntry(directory.Root);
        await File.WriteAllBytesAsync(entry.Path, new byte[] { 1, 2, 3 }, token);
        var output = Path.Combine(directory.Root, "metadata.json");
        var request = new SceneExportRequest(entry, directory.Root, output, new SceneCompositorOptions(),
            skipExpectedFailures: true, format: SceneExportFormat.Json);

        await Assert.ThrowsAsync<InvalidDataException>(() => new SceneExportOperation().ExecuteAsync(request, token));

        Assert.False(File.Exists(output));
        AssertSourceClosed(entry.Path);
    }

    /// <summary>Cancellation before admission creates no output, and cancellation after one publication keeps only that result.</summary>
    /// <param name="asJson">Whether the captured request uses JSON or text serialization.</param>
    /// <returns>Completion after both cancellation boundaries settle and release the source.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationRetainsPublishedMetadataAndStopsFollowingItems(bool asJson)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var entry = CreateEntry(directory.Root);
        var format = asJson ? SceneExportFormat.Json : SceneExportFormat.Text;
        var first = new SceneExportRequest(entry, directory.Root, Path.Combine(directory.Root, "first"),
            new SceneCompositorOptions(), format: format);
        var second = new SceneExportRequest(entry, directory.Root, Path.Combine(directory.Root, "second"),
            new SceneCompositorOptions(), format: format);
        var operation = new SceneExportOperation();
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(first, canceled.Token));

        Assert.False(File.Exists(first.Destination));
        AssertSourceClosed(entry.Path);
        await using var job = new OwnedSequentialJob<SceneExportRequest, bool>(operation);
        var result = await job.RunAsync(new SequentialOperationRequest<SceneExportRequest, bool>([first, second],
            completed: _ => job.Cancel()), cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Canceled, result.Outcome);
        Assert.True(Assert.Single(result.Results).Result);
        Assert.True(File.Exists(first.Destination));
        Assert.False(File.Exists(second.Destination));
        AssertSourceClosed(entry.Path);
    }

    /// <summary>Existing callers still select PNG and retain the legacy art-missing batch skip behavior.</summary>
    /// <returns>Completion after default requests fail or skip companion-art preparation according to the original policy.</returns>
    [Fact]
    public async Task DefaultFormatRetainsPngPathsAndBatchSkipPolicy()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var entry = CreateEntry(directory.Root);
        var output = Path.Combine(directory.Root, "default.png");
        var selected = new SceneExportRequest(entry, directory.Root, output, new SceneCompositorOptions());
        var batch = new SceneExportRequest(entry, directory.Root, output, new SceneCompositorOptions(),
            requireDrawableArt: true, skipExpectedFailures: true);
        Assert.Equal(SceneExportFormat.Png, selected.Format);
        Assert.Equal(SceneExportFormat.Png, batch.Format);
        Assert.Equal(Path.Combine(directory.Root, "out", "Scenes", "chapter", "room.png"),
            SceneExportOperation.GuiDestination(directory.Root, Path.Combine(directory.Root, "out"), entry));
        var operation = new SceneExportOperation();

        await Assert.ThrowsAsync<FileNotFoundException>(() => operation.ExecuteAsync(selected, token));
        Assert.False(await operation.ExecuteAsync(batch, token));

        Assert.False(File.Exists(output));
        AssertSourceClosed(entry.Path);
    }

    /// <summary>Each format preserves nested source directories while sources outside the root remain contained in the output.</summary>
    /// <param name="formatValue">The captured output representation.</param>
    /// <param name="extension">Its established file extension.</param>
    [Theory]
    [InlineData((int)SceneExportFormat.Png, ".png")]
    [InlineData((int)SceneExportFormat.Text, ".txt")]
    [InlineData((int)SceneExportFormat.Json, ".json")]
    public void FormatChangesOnlyTheDestinationExtension(int formatValue, string extension)
    {
        using var directory = new ModelExportTestDirectory();
        var entry = CreateEntry(directory.Root);
        var output = Path.Combine(directory.Root, "output");
        var format = (SceneExportFormat)formatValue;

        Assert.Equal(Path.Combine(output, "Scenes", "chapter", "room" + extension),
            SceneExportOperation.GuiDestination(directory.Root, output, entry, format));
        Assert.Equal(Path.Combine(output, "room" + extension),
            SceneExportOperation.GuiDestination(Path.Combine(directory.Root, "other-source"), output, entry, format));
    }

    /// <summary>Creates an actual generation-two scene with an explicitly absent art container under a nested source path.</summary>
    /// <param name="root">The isolated test directory owned by the caller.</param>
    /// <returns>The scene occurrence and companion path that PNG composition would attempt to open.</returns>
    private static SceneEntry CreateEntry(string root)
    {
        var relative = Path.Combine("Scenes", "chapter", "room.scn");
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, SceneFileSourceFixture.Create("generation2"));
        return new SceneEntry
        {
            Path = path,
            Stem = "room",
            RelativePath = relative,
            Generation = SceneGeneration.Generation2,
            ArtContainer = Path.Combine(root, "missing-art.omt")
        };
    }

    /// <summary>Proves that completed, failed and canceled operations leave no source file handle owned by the job.</summary>
    /// <param name="path">The original source file, still owned by the test fixture.</param>
    private static void AssertSourceClosed(string path)
    {
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }
}
