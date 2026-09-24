// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks direct model inputs and terminal GUI job accounting without decoding models or launching writers.</summary>
public sealed class ModelDirectSourceJobTests
{
    /// <summary>A nested selection retains the originally opened source root and rejects an existing file outside it.</summary>
    /// <returns>Completion after temporary source files and the borrowed folder source retire.</returns>
    [Fact]
    public async Task FileInputPreservesOriginalRootAndRejectsEscape()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "opened");
        var path = await WriteSourceAsync(sourceRoot, "GameData/models/nested/model.ase", "ordinary text", token);
        var outside = await WriteSourceAsync(fixture.Root, "opened-other/model.ase", "outside", token);
        await using var source = new FolderAssetSource(sourceRoot);

        var input = ModelWorkflow.CreateFileInput(source, sourceRoot, path);

        Assert.Same(source, input.Source.Source);
        Assert.Equal(source.Id, input.Source.Reference.SourceId);
        Assert.Equal("GameData/models/nested/model.ase", input.Source.Reference.Path);
        Assert.Equal(Path.GetFullPath(path), input.PhysicalInputPath);
        Assert.Equal(Path.GetFullPath(path), input.Source.Entry.Provenance);
        Assert.Equal(new FileInfo(path).Length, input.Source.Length);
        Assert.True(input.ExplicitlyNamed);
        Assert.Throws<ArgumentException>(() => ModelWorkflow.CreateFileInput(source, sourceRoot, outside));
    }

    /// <summary>The request snapshots input membership and keeps physical source units separate from the writer multiplier.</summary>
    /// <returns>Completion after metadata-only request creation and source retirement.</returns>
    [Fact]
    public async Task ConversionRequestCapturesWriterOptionsAndSourceUnits()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "sources");
        var path = await WriteSourceAsync(sourceRoot, "model.ase", "ordinary text", token);
        var output = Path.Combine(fixture.Root, "exports", "chosen.blend");
        await using var source = new FolderAssetSource(sourceRoot);
        var input = ModelWorkflow.CreateFileInput(source, sourceRoot, path);
        var inputs = new List<ModelInputItem> { input };
        var options = new ModelConvertOptions("blend", scale: 2.5, overwrite: true);

        var request = ModelWorkflow.CreateConversionRequest(inputs, output, options, 0.025, token);
        inputs.Clear();

        Assert.Same(input, Assert.Single(request.Output.Inputs));
        Assert.Equal(Path.GetFullPath(output), request.Output.OutputPath);
        Assert.Equal("blend", request.Output.Options.Format);
        Assert.Equal(2.5, request.Output.Options.Scale);
        Assert.True(request.Output.Options.Overwrite);
        Assert.Equal("0.025", request.AppOptions[AseModelUnits.OptionName]);
        Assert.Null(request.Output.ReportPath);
        Assert.False(Directory.Exists(Path.GetDirectoryName(output)));
    }

    /// <summary>The actual Shared registry reports non-model content through the GUI observer without creating output or taking its source.</summary>
    /// <returns>Completion after content probing, shared job retirement and a new read from the still-borrowed source.</returns>
    [Fact]
    public async Task NonModelIsReportedWithoutSkipMemoryAdmissionOrSourceDisposal()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "sources");
        const string contents = "This file has an ASE extension but contains ordinary text.";
        var path = await WriteSourceAsync(sourceRoot, "nested/model.ase", contents, token);
        var output = Path.Combine(fixture.Root, "exports");
        await using var source = new FolderAssetSource(sourceRoot);
        var input = ModelWorkflow.CreateFileInput(source, sourceRoot, path);
        var conversion = ModelWorkflow.CreateConversionRequest([input], output, new ModelConvertOptions(), 1, token);
        var observations = new List<ModelConvertResult>();
        var request = new ModelExportJobRequest(conversion, observations.Add);
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(new ModelExportJobOperation());

        var terminal = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>([request]),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, terminal.Outcome);
        Assert.Null(terminal.ExecutionFailure);
        Assert.False(Assert.Single(terminal.Results).Result);
        Assert.False(job.IsRunning);
        var result = Assert.Single(observations);
        var item = Assert.Single(result.Items);
        Assert.Equal(ModelItemOutcome.NotAModel, item.Outcome);
        Assert.Equal(1, result.ExitCode);
        Assert.Same(input, item.Item.Input);
        Assert.Null(item.Memory);
        Assert.Null(item.Coverage);
        Assert.Null(item.UnretiredInput);
        Assert.Null(item.UnretiredCache);
        Assert.False(Directory.Exists(output));
        await using var stream = await source.OpenReadAsync(input.Source.Reference, token);
        using var reader = new StreamReader(stream);
        Assert.Equal(contents, await reader.ReadToEndAsync(token));
    }

    /// <summary>A canceled direct operation propagates cancellation and a canceled job retires without observing a conversion or disposing its input.</summary>
    /// <returns>Completion after both cancellation paths settle and the caller verifies its source remains readable.</returns>
    [Fact]
    public async Task PreCanceledConversionRetiresWithoutOutputOrCompletionCallback()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(fixture.Root, "sources");
        var path = await WriteSourceAsync(sourceRoot, "model.ase", "ordinary text", token);
        var output = Path.Combine(fixture.Root, "exports");
        await using var source = new FolderAssetSource(sourceRoot);
        var input = ModelWorkflow.CreateFileInput(source, sourceRoot, path);
        var conversion = ModelWorkflow.CreateConversionRequest([input], output, new ModelConvertOptions(), 1, token);
        var observations = new List<ModelConvertResult>();
        var request = new ModelExportJobRequest(conversion, observations.Add);
        var operation = new ModelExportJobOperation();
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(request, canceled.Token));
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(operation);
        var terminal = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>([request]),
            cancellationToken: canceled.Token);

        Assert.Equal(OperationJobOutcome.Canceled, terminal.Outcome);
        Assert.True(terminal.CancellationRequested);
        Assert.Null(terminal.ExecutionFailure);
        Assert.Null(terminal.CancellationFailure);
        Assert.Empty(terminal.Results);
        Assert.False(job.IsRunning);
        Assert.Empty(observations);
        Assert.False(Directory.Exists(output));
        await using var stream = await source.OpenReadAsync(input.Source.Reference, token);
        Assert.True(stream.CanRead);
        Assert.Equal(new FileInfo(path).Length, stream.Length);
    }

    /// <summary>Writes a tiny source file below the existing test fixture's owned directory.</summary>
    /// <param name="root">The fixture-owned source root.</param>
    /// <param name="relativePath">A literal source-relative fixture filename.</param>
    /// <param name="contents">Small non-model content used by metadata or content-probe checks.</param>
    /// <param name="cancellationToken">Cancels fixture writes.</param>
    /// <returns>The physical path used for exact source identity and output collision planning.</returns>
    private static async Task<string> WriteSourceAsync(string root, string relativePath, string contents,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, contents, cancellationToken);
        return path;
    }
}
