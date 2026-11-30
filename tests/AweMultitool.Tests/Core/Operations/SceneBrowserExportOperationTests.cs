// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Scene;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks chapter adoption of existing browser jobs without changing chapter serialization or scene export policy.</summary>
public sealed class SceneBrowserExportOperationTests
{
    /// <summary>Parsed chapters export after source removal with the existing start markers, path order and platform newlines.</summary>
    /// <returns>Completion after the browser adapter and established serializer publish the same independently expected bytes.</returns>
    [Fact]
    public async Task ChapterUsesExistingSerializerAfterSourceDeletion()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var source = await CaptureChapterAsync(input, Path.Combine("area", "room.loc"), token);
        var output = Path.Combine(directory.Root, "selected");
        var expected = Path.Combine(directory.Root, "established.txt");
        var request = new SceneBrowserExportRequest(source, input, output);
        Assert.True(await new SceneRecordExportOperation().ExecuteAsync(new SceneRecordExportRequest(source.Chapter, expected), token));

        Assert.True(await new SceneBrowserExportOperation().ExecuteAsync(request, token));

        Assert.Equal(input, request.Root);
        Assert.Equal(source.Path, request.SourcePath);
        Assert.Null(request.SceneRequest);
        Assert.Same(source.Chapter, request.ChapterRequest!.Chapter);
        Assert.Equal(Path.Combine(output, "area", "room.loc.txt"), request.Destination);
        var expectedBytes = Encoding.UTF8.GetBytes("start\tScenes\\café.sb5" + Environment.NewLine +
            "start\tScenes\\marked.sb5" + Environment.NewLine + "\tScenes\\plain.sb5" + Environment.NewLine);
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(expected, token));
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(request.Destination, token));
        Assert.Equal(request.Destination, Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories)));
        Assert.False(File.Exists(source.Path));
    }

    /// <summary>Chapter names retain relative folders and remain distinct from a same-stem scene's text export.</summary>
    /// <returns>Completion after all three output identities and the unchanged wrapped scene request are checked.</returns>
    [Fact]
    public async Task DuplicateChapterNamesAndSameStemScenesDoNotCollide()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var output = Path.Combine(directory.Root, "selected");
        var first = await CaptureChapterAsync(input, Path.Combine("area-a", "room.loc"), token);
        var second = await CaptureChapterAsync(input, Path.Combine("area-b", "room.LOC"), token);
        var scene = await WriteSceneAsync(input, Path.Combine("area-a", "room.scn"), token);
        var sceneRequest = new SceneExportRequest(scene, input, output, new SceneCompositorOptions(),
            useRelativeLayout: true, format: SceneExportFormat.Text);
        var wrappedScene = new SceneBrowserExportRequest(sceneRequest);
        var operation = new SceneBrowserExportOperation();

        Assert.True(await operation.ExecuteAsync(new SceneBrowserExportRequest(first, input, output), token));
        Assert.True(await operation.ExecuteAsync(new SceneBrowserExportRequest(second, input, output), token));
        Assert.True(await operation.ExecuteAsync(wrappedScene, token));

        Assert.Same(sceneRequest, wrappedScene.SceneRequest);
        Assert.Null(wrappedScene.ChapterRequest);
        Assert.Equal(scene.Path, wrappedScene.SourcePath);
        Assert.Equal(Path.Combine(output, "area-a", "room.txt"), wrappedScene.Destination);
        Assert.True(File.Exists(Path.Combine(output, "area-a", "room.loc.txt")));
        Assert.True(File.Exists(Path.Combine(output, "area-b", "room.loc.txt")));
        Assert.StartsWith("# room.scn generation 2,", await File.ReadAllTextAsync(wrappedScene.Destination, token));
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        using var exclusive = File.Open(scene.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(272, exclusive.Length);
    }

    /// <summary>A chapter outside the captured root uses the established filename fallback inside the selected output folder.</summary>
    /// <returns>Completion after the resulting path and absent outside publication are checked.</returns>
    [Fact]
    public async Task OutsideRootChapterUsesContainedFilenameFallback()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var source = await CaptureChapterAsync(Path.Combine(directory.Root, "other"), "room.loc", token);
        var output = Path.Combine(directory.Root, "selected");
        var request = new SceneBrowserExportRequest(source, Path.Combine(directory.Root, "captured"), output);

        Assert.True(await new SceneBrowserExportOperation().ExecuteAsync(request, token));

        Assert.Equal(Path.Combine(output, "room.loc.txt"), request.Destination);
        Assert.Equal(request.Destination, Assert.Single(Directory.GetFiles(output)));
        Assert.False(File.Exists(Path.Combine(directory.Root, "other", "room.loc.txt")));
    }

    /// <summary>Cancellation preserves previous chapter bytes, avoids new output directories and propagates the caller's token.</summary>
    /// <returns>Completion after replacement and first-publication destinations are checked.</returns>
    [Fact]
    public async Task CancellationLeavesExistingChapterOutputUntouched()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var source = await CaptureChapterAsync(input, "room.loc", token);
        var output = Path.Combine(directory.Root, "selected");
        Directory.CreateDirectory(output);
        var request = new SceneBrowserExportRequest(source, input, output);
        byte[] original = [0xef, 0xbb, 0xbf, 0x00, 0xff];
        await File.WriteAllBytesAsync(request.Destination, original, token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancellation.CancelAsync();
        var operation = new SceneBrowserExportOperation();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(request, cancellation.Token));
        var newOutput = Path.Combine(directory.Root, "new-output");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(
            new SceneBrowserExportRequest(source, input, newOutput), cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(original, await File.ReadAllBytesAsync(request.Destination, token));
        Assert.Equal(request.Destination, Assert.Single(Directory.GetFiles(output)));
        Assert.False(Directory.Exists(newOutput));
    }

    /// <summary>Recoverable chapter publication failure preserves later chapter and scene outputs and original conflicting content.</summary>
    /// <returns>Completion after the shared job retains each outcome and removes failed staging files.</returns>
    [Fact]
    public async Task RecoverableFailureDoesNotStopLaterChapterAndSceneExports()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var output = Path.Combine(directory.Root, "selected");
        var denied = await CaptureChapterAsync(input, Path.Combine("area-a", "room.loc"), token);
        var accepted = await CaptureChapterAsync(input, Path.Combine("area-b", "room.loc"), token);
        var scene = await WriteSceneAsync(input, Path.Combine("area-a", "room.scn"), token);
        var first = new SceneBrowserExportRequest(denied, input, output);
        var second = new SceneBrowserExportRequest(accepted, input, output);
        var third = new SceneBrowserExportRequest(new SceneExportRequest(scene, input, output,
            new SceneCompositorOptions(), useRelativeLayout: true, format: SceneExportFormat.Json));
        Directory.CreateDirectory(first.Destination);
        var sentinel = Path.Combine(first.Destination, "keep");
        byte[] original = [0xff, 0x00];
        await File.WriteAllBytesAsync(sentinel, original, token);
        await using var job = new OwnedSequentialJob<SceneBrowserExportRequest, OperationAttempt<bool>>(
            new RecoverableOperation<SceneBrowserExportRequest, bool>(new SceneBrowserExportOperation(),
                error => error is IOException or UnauthorizedAccessException or InvalidDataException));

        var result = await job.RunAsync(new SequentialOperationRequest<SceneBrowserExportRequest, OperationAttempt<bool>>(
            [first, second, third]), cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Null(result.ExecutionFailure);
        Assert.Equal([false, true, true], result.Results.Select(item => item.Result.IsSuccess));
        Assert.True(result.Results[0].Result.Failure is IOException or UnauthorizedAccessException);
        Assert.True(result.Results[1].Result.Value);
        Assert.True(result.Results[2].Result.Value);
        Assert.Equal(original, await File.ReadAllBytesAsync(sentinel, token));
        Assert.True(File.Exists(second.Destination));
        Assert.True(File.Exists(third.Destination));
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        Assert.Empty(Directory.GetFiles(output, ".multitool-export-*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>The wrapper preserves existing PNG expected-failure skips and metadata exceptions without changing request identity.</summary>
    /// <param name="metadata">Whether the original scene request selects JSON instead of PNG.</param>
    /// <returns>Completion after the delegated missing-source outcome and absent output are checked.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SceneFailurePoliciesRemainUnchanged(bool metadata)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var entry = new SceneEntry
        {
            Path = Path.Combine(directory.Root, "missing.scn"),
            Stem = "missing",
            RelativePath = "missing.scn",
            Generation = SceneGeneration.Generation2
        };
        var destination = Path.Combine(directory.Root, "selected", metadata ? "scene.custom" : "image.custom");
        var scene = new SceneExportRequest(entry, directory.Root, destination, new SceneCompositorOptions(),
            skipExpectedFailures: true, format: metadata ? SceneExportFormat.Json : SceneExportFormat.Png);
        var request = new SceneBrowserExportRequest(scene);
        var operation = new SceneBrowserExportOperation();

        if (metadata) await Assert.ThrowsAsync<FileNotFoundException>(() => operation.ExecuteAsync(request, token));
        else Assert.False(await operation.ExecuteAsync(request, token));

        Assert.Same(scene, request.SceneRequest);
        Assert.Equal(destination, request.Destination);
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
    }

    /// <summary>Parses real chapter bytes and removes the closed owned source before returning its retained metadata.</summary>
    /// <param name="root">The owned source directory.</param>
    /// <param name="relative">The source-relative identity used for export planning.</param>
    /// <param name="cancellationToken">The test lifetime for file I/O and parsing.</param>
    /// <returns>An original-path chapter occurrence with independently decoded flag and marker start states.</returns>
    private static async Task<ChapterSource> CaptureChapterAsync(string root, string relative, CancellationToken cancellationToken)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[2 + 258 * 3];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, 3);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), 1);
        Encoding.Latin1.GetBytes("Scenes\\café.sb5").CopyTo(bytes, 4);
        "*Scenes\\marked.sb5"u8.CopyTo(bytes.AsSpan(262));
        "Scenes\\plain.sb5"u8.CopyTo(bytes.AsSpan(520));
        await File.WriteAllBytesAsync(path, bytes, cancellationToken);
        ChapterIndex chapter;
        using (var stream = File.OpenRead(path))
            chapter = ChapterIndex.Parse(stream, Path.GetFileName(path), cancellationToken);
        File.Delete(path);
        return new ChapterSource(path, chapter);
    }

    /// <summary>Creates a minimal complete scene handled by the existing metadata export operation.</summary>
    /// <param name="root">The owned source directory.</param>
    /// <param name="relative">The captured scene occurrence path.</param>
    /// <param name="cancellationToken">The test's file-writing lifetime.</param>
    /// <returns>The actual on-disk scene entry without companion art requirements.</returns>
    private static async Task<SceneEntry> WriteSceneAsync(string root, string relative, CancellationToken cancellationToken)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, SceneFileSourceFixture.Create("generation2"), cancellationToken);
        return new SceneEntry
        {
            Path = path,
            Stem = Path.GetFileNameWithoutExtension(path),
            RelativePath = relative,
            Generation = SceneGeneration.Generation2
        };
    }
}
