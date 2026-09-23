using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Verifies prepared texture publication and failure policy through registered operations and the shared job owner.</summary>
public sealed class ModelTextureExportTests
{
    /// <summary>Exact PNG bytes and sparse ordinals survive export while artist directories and unsafe leaf characters are removed.</summary>
    /// <returns>Completion after both registered texture writes have committed their original payloads.</returns>
    [Fact]
    public async Task RegisteredExportPreservesBytesRelativePathsAndSourceOrdinals()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var png = ImageWriter.WritePngToMemory(1, 1, [255, 0, 0, 128]);
        var original = png.ToArray();
        var relative = Path.Combine("scenes", "level", "model.gr2");
        const string artistPath = "C:\\artist\\..\\art\\bad<>:\"|?*.bmp";
        var first = new ModelTextureExportRequest(Item(4, artistPath, png), fixture.Root, relative);
        var second = new ModelTextureExportRequest(Item(7, artistPath, png), fixture.Root, relative);

        var firstOutput = await AweOperations.ExportModelTextureAsync(first, token);
        var secondOutput = await AweOperations.ExportModelTextureAsync(second, token);

        Assert.Equal(Path.Combine(fixture.Root, "scenes", "level", "model", "4-bad_______.png"), firstOutput);
        Assert.Equal(Path.Combine(fixture.Root, "scenes", "level", "model", "7-bad_______.png"), secondOutput);
        Assert.Equal(original, await File.ReadAllBytesAsync(firstOutput, token));
        Assert.Equal(original, await File.ReadAllBytesAsync(secondOutput, token));
        Assert.Equal(original, png);
        Assert.Equal(2, Directory.GetFiles(fixture.Root, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>A middle destination failure is observed once while prior and later texture outputs retain their source identities.</summary>
    /// <returns>Completion after the actual shared sequential job preserves both successful PNGs.</returns>
    [Fact]
    public async Task BatchFailureKeepsPriorAndLaterOutputs()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var outputRoot = Path.Combine(fixture.Root, "output");
        Directory.CreateDirectory(outputRoot);
        var blocker = Path.Combine(outputRoot, "blocked");
        await File.WriteAllTextAsync(blocker, "existing destination blocker", token);
        var png = ImageWriter.WritePngToMemory(1, 1, [10, 20, 30, 255]);
        var failures = new List<(string Source, Exception Error)>();
        string[] directories = ["first", "blocked", "last"];
        var relativeSources = directories.Select(directory => Path.Combine(directory, "same.grn")).ToArray();
        var requests = relativeSources.Select(relative => new ModelExportJobRequest(
            new ModelTextureExportRequest(Item(3, "surface.bmp", png), outputRoot, relative),
            error => failures.Add((relative, error)))).ToArray();
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(new ModelExportJobOperation());

        var result = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>(requests),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Null(result.ExecutionFailure);
        Assert.Equal<bool>([true, false, true], result.Results.Select(item => item.Result));
        Assert.Equal(relativeSources, result.Results.Select(item => item.Input.Texture!.RelativeSource));
        var failure = Assert.Single(failures);
        Assert.Equal(Path.Combine("blocked", "same.grn"), failure.Source);
        Assert.IsAssignableFrom<IOException>(failure.Error);
        Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(outputRoot, "first", "same", "3-surface.png"), token));
        Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(outputRoot, "last", "same", "3-surface.png"), token));
        Assert.Equal("existing destination blocker", await File.ReadAllTextAsync(blocker, token));
        Assert.Equal(3, Directory.GetFiles(outputRoot, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Cancellation preserves an existing PNG and stops later items without converting cancellation into an asset failure.</summary>
    /// <returns>Completion after direct cancellation and a canceled shared job retain their confirmed outputs.</returns>
    [Fact]
    public async Task CancellationPreservesExistingOutputWithoutItemFailure()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var png = ImageWriter.WritePngToMemory(1, 1, [255, 0, 0, 255]);
        var original = ImageWriter.WritePngToMemory(1, 1, [0, 255, 0, 255]);
        var existing = Path.Combine(fixture.Root, "second", "model", "1-surface.png");
        Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
        await File.WriteAllBytesAsync(existing, original, token);
        var failures = new List<Exception>();
        var first = new ModelExportJobRequest(new ModelTextureExportRequest(
            Item(1, "surface.bmp", png), fixture.Root, Path.Combine("first", "model.grn")), failures.Add);
        var second = new ModelExportJobRequest(new ModelTextureExportRequest(
            Item(1, "surface.bmp", png), fixture.Root, Path.Combine("second", "model.grn")), failures.Add);
        var third = new ModelExportJobRequest(new ModelTextureExportRequest(
            Item(1, "surface.bmp", png), fixture.Root, Path.Combine("last", "model.grn")), failures.Add);
        var operation = new ModelExportJobOperation();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancellation.CancelAsync();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(second, cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Empty(failures);
        Assert.Equal(original, await File.ReadAllBytesAsync(existing, token));

        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(operation);
        var result = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>(
            [first, second, third], starting: (index, _) => { if (index == 1) job.Cancel(); }), cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Canceled, result.Outcome);
        Assert.True(result.CancellationRequested);
        Assert.Null(result.ExecutionFailure);
        Assert.Null(result.CancellationFailure);
        Assert.True(Assert.Single(result.Results).Result);
        Assert.Empty(failures);
        Assert.Equal(original, await File.ReadAllBytesAsync(existing, token));
        Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(fixture.Root, "first", "model", "1-surface.png"), token));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "last")));
        Assert.Equal(2, Directory.GetFiles(fixture.Root, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Selected unsupported texture export retains its explicit error instead of reporting a successful empty file.</summary>
    /// <returns>Completion after the registered handler and shared selected-item adapter reject the unsupported occurrence.</returns>
    [Fact]
    public async Task SelectedUnsupportedTextureFailurePropagates()
    {
        using var fixture = new ModelExportTestDirectory();
        var item = new GrannyTextureExportItem(2, "surface.bmp", 3, GrannyTextureExportKind.ProprietaryBink, null);
        var request = new ModelTextureExportRequest(item, fixture.Root, "model.gr2");
        await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.ExportModelTextureAsync(request, TestContext.Current.CancellationToken));
        var operation = new ModelExportJobOperation();
        await Assert.ThrowsAsync<ArgumentException>(() => operation.ExecuteAsync(new ModelExportJobRequest(request),
            TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(fixture.Root));
    }

    /// <summary>Captures one already encoded texture with a distinct display label and artist-authored source identity.</summary>
    /// <param name="ordinal">The original one-based source slot, which must not be renumbered by the operation.</param>
    /// <param name="sourceName">The raw artist path used only for safe leaf naming.</param>
    /// <param name="png">Stable encoded PNG memory borrowed through each awaited export.</param>
    /// <returns>A decoded texture occurrence admitted by the production writer.</returns>
    private static GrannyTextureExportItem Item(int ordinal, string sourceName, byte[] png) =>
        new(ordinal, sourceName, 1, GrannyTextureExportKind.Decoded,
            new ModelTexture { Name = "Display label must not replace source naming", PngBytes = png, Width = 1, Height = 1 });
}
