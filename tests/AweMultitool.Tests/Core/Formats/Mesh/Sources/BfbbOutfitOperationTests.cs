// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;

namespace AweMultitool.Tests.Core.Formats.Mesh.Sources;

/// <summary>Checks captured outfit options and actual executable admission without host-memory or filesystem dependencies.</summary>
public sealed class BfbbOutfitOperationTests
{
    private const long OutfitAllowance = 8L * 512 * 1024 * 1024 + 2L * 128 * 1024 * 1024;
    private const long AnimationAllowance = 8L * 512 * 1024 * 1024;

    /// <summary>Every existing operation reserves the independent outfit allowance and keeps explicit animation additive.</summary>
    /// <param name="perInput">Whether immutable item choices override the batch application option bag.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CapturedOutfitAllowanceIsIndependentOfAnimationAcrossOperations(bool perInput)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new BfbbOutfitTestSource();
        var entry = source.Add("models/body.gr2", [], "body");
        var original = BfbbOutfitModelSourceTests.Input(source, entry);
        var baseline = ModelWorkflow.EstimateMemory(original);
        var outfitOptions = BfbbOutfitModelSourceTests.Options("./outfits/coat.gr2", "chosen");
        var input = perInput ? original.WithReaderOptions(outfitOptions) : original;
        var readerOptions = perInput ? null : outfitOptions;
        var output = Path.GetFullPath(Path.Combine("TestOutput", "bfbb-outfit", "unused-output"));
        var conversion = ModelWorkflow.CreateConversionRequest([input], output, new ModelConvertOptions("glb"),
            .01, omtShapeOrdinal: null, readerOptions: readerOptions, cancellationToken: token);
        var inspection = ModelWorkflow.CreateInspectionRequest(input, .01, readerOptions: readerOptions, cancellationToken: token);
        var validation = ModelWorkflow.CreateValidationRequest(input, .01, readerOptions: readerOptions, cancellationToken: token);
        var fidelity = ModelWorkflow.CreateFidelityRequest(input, new ModelConvertOptions("glb"), .01,
            readerOptions: readerOptions, cancellationToken: token);
        using var destination = new MemoryStream();
        var dump = ModelWorkflow.CreateDumpRequest(input, destination, sourceMetersPerUnit: .01,
            readerOptions: readerOptions, cancellationToken: token);
        var package = ModelWorkflow.CreatePackageRequest(input, output + ".zip", new ModelConvertOptions("blend"),
            .01, readerOptions: readerOptions, cancellationToken: token);
        outfitOptions[GrannyModelSourceOptions.BfbbOutfitSourceOption] = "changed-after-capture.gr2";
        outfitOptions.Clear();
        ModelMemoryEstimate[] estimates =
        [conversion.EstimateMemory(input), inspection.EstimateMemory(input), validation.EstimateMemory(input),
            fidelity.EstimateMemory(input), dump.EstimateMemory(input), package.EstimateMemory(input)];

        Assert.All(estimates, estimate =>
        {
            Assert.Equal(baseline.CompanionBytes + OutfitAllowance, estimate.CompanionBytes);
            Assert.Equal(baseline.RequiredAvailableBytes + OutfitAllowance, estimate.RequiredAvailableBytes);
            Assert.Equal(baseline.SourceBytes, estimate.SourceBytes);
        });
        var captured = perInput ? input.ReaderOptions : inspection.AppOptions;
        Assert.Equal("./outfits/coat.gr2", captured[GrannyModelSourceOptions.BfbbOutfitSourceOption]);
        Assert.Equal("chosen", captured[GrannyModelSourceOptions.BfbbOutfitOccurrenceOption]);
        var bothOptions = BfbbOutfitModelSourceTests.Options("./outfits/coat.gr2", "chosen");
        bothOptions.Add(GrannyModelSourceOptions.AnimationSourceOption, "./clips/idle.gr2");
        var both = ModelWorkflow.CreateInspectionRequest(original, .01, readerOptions: bothOptions, cancellationToken: token);
        Assert.Equal(baseline.CompanionBytes + OutfitAllowance + AnimationAllowance, both.EstimateMemory(original).CompanionBytes);
        var animationOnly = ModelWorkflow.CreateInspectionRequest(original, .01,
            readerOptions: new Dictionary<string, string> { [GrannyModelSourceOptions.AnimationSourceOption] = "./clips/idle.gr2" },
            cancellationToken: token);
        Assert.Equal(baseline.CompanionBytes + AnimationAllowance, animationOnly.EstimateMemory(original).CompanionBytes);
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
        Assert.True(destination.CanWrite);
    }

    /// <summary>The same observed capacity admits the standalone actor but never opens its outfit before enlarged admission.</summary>
    [Fact]
    public async Task OutfitMemoryAdmissionPrecedesFullReadAndCompanionOpening()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new BfbbOutfitTestSource();
        var body = source.Add("models/body.gr2", BfbbOutfitModelSourceTests.ModelBytes(), "body");
        var outfit = source.Add("outfits/coat.gr2", [0xff], "chosen");
        var input = BfbbOutfitModelSourceTests.Input(source, body);
        var baseline = ModelWorkflow.CreateValidationRequest(input, .01, cancellationToken: token);
        var available = baseline.EstimateMemory(input).RequiredAvailableBytes;
        var standaloneOperation = new ModelInfoOperation(ModelWorkflow.CreateReaders(), new ModelWriterRegistry([]),
            new ModelMemoryGate(() => new ModelMemorySample(available)));

        var standalone = await standaloneOperation.ExecuteAsync(baseline, token);

        Assert.True(standalone.Status == ModelInfoStatus.Completed, standalone.Reason);
        Assert.Equal(0, standalone.ExitCode);
        Assert.Equal("awt.gr2", standalone.Document!.Format);
        Assert.Equal(3, standalone.Document.Vertices);
        Assert.Equal(body.Reference.ToString(), standalone.Document.SourceIdentity);
        Assert.DoesNotContain(source.Opened, opened => opened.Reference == outfit.Reference);
        Assert.All(source.Opened, opened => Assert.True(opened.Stream.Disposed));
        var before = source.Opened.Count;
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(token);
        var selected = ModelWorkflow.CreateValidationRequest(input, .01,
            readerOptions: BfbbOutfitModelSourceTests.Options("./outfits/coat.gr2", "chosen"), cancellationToken: token);
        Assert.True(selected.EstimateMemory(input).RequiredAvailableBytes > available);
        var observations = 0;
        var selectedOperation = new ModelInfoOperation(ModelWorkflow.CreateReaders(), new ModelWriterRegistry([]),
            new ModelMemoryGate(() =>
            {
                Interlocked.Increment(ref observations);
                // Stop the real admission wait after its insufficient observation; no timer sleep is necessary.
                waiting.Cancel();
                return new ModelMemorySample(available);
            }));

        var blocked = await selectedOperation.ExecuteAsync(selected, waiting.Token);

        Assert.Equal(ModelInfoStatus.Canceled, blocked.Status);
        Assert.Equal(130, blocked.ExitCode);
        Assert.Equal(1, observations);
        Assert.NotNull(blocked.Memory);
        Assert.Equal(selected.EstimateMemory(input).RequiredAvailableBytes, blocked.Memory.Estimate.RequiredAvailableBytes);
        Assert.Null(blocked.Memory.AdmissionCapacity);
        var probe = Assert.Single(source.Opened.Skip(before));
        Assert.Equal(body.Reference, probe.Reference);
        Assert.True(probe.Stream.Disposed);
        Assert.DoesNotContain(source.Opened, opened => opened.Reference == outfit.Reference);
        Assert.Null(blocked.Document);
        Assert.Null(blocked.UnretiredInput);
        Assert.Null(blocked.UnretiredCache);
        Assert.Null(blocked.CleanupFailure);
        Assert.False(source.Disposed);
    }
}
