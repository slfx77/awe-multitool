// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks inspection request capture and explicit animation selection through the actual Shared operation.</summary>
public sealed class ModelInspectionSelectionTests
{
    /// <summary>Inspection preserves an immutable selection and reserves the same external companion work as conversion.</summary>
    [Fact]
    public async Task CapturedSelectionKeepsIdentityAndConversionMemoryPolicy()
    {
        await using var source = new GrannyModelSourceTestSource();
        var input = Input(source, []);
        var options = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.OwnAnimationOption] = "false",
            [GrannyModelSourceOptions.AnimationSourceOption] = "./clips/Idle.gr2",
            [GrannyModelSourceOptions.AnimationOccurrenceOption] = "entry-7"
        };
        var inspection = ModelWorkflow.CreateInspectionRequest(input, .01, readerOptions: options,
            cancellationToken: TestContext.Current.CancellationToken);
        var conversion = ModelWorkflow.CreateConversionRequest([input], Path.Combine(Path.GetTempPath(), "unused-selection-output"),
            new ModelConvertOptions(), .01, null, options, TestContext.Current.CancellationToken);
        var rest = ModelWorkflow.CreateInspectionRequest(input, null, cancellationToken: TestContext.Current.CancellationToken);
        options[GrannyModelSourceOptions.AnimationSourceOption] = "./clips/run.gr2";
        options.Clear();

        Assert.Same(input, inspection.Input);
        Assert.Equal("./clips/Idle.gr2", inspection.AppOptions[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("entry-7", inspection.AppOptions[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        Assert.Equal("false", inspection.AppOptions[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Equal("0.01", inspection.AppOptions[AseModelUnits.OptionName]);
        Assert.Equal(conversion.EstimateMemory(input).RequiredAvailableBytes, inspection.EstimateMemory(input).RequiredAvailableBytes);
        Assert.True(inspection.EstimateMemory(input).RequiredAvailableBytes > rest.EstimateMemory(input).RequiredAvailableBytes);
        Assert.Empty(rest.AppOptions);
        Assert.Null(inspection.Writers);
        Assert.Equal(ModelNativeDetail.Metadata, inspection.NativeDetail);
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>Only an explicit own or external clip changes inspection from rest pose to animated content.</summary>
    /// <param name="external">Whether to choose an exact external occurrence instead of the model's own clip.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedInspectionUsesTheCapturedAnimation(bool external)
    {
        var last = Matrix4x4.Identity;
        last.M21 = .5f;
        var clip = GrnScaleShearAnimationTests.Source(1, Matrix4x4.Identity, last);
        var model = external
            ? GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)])
            : GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)], clip);
        await using var source = new GrannyModelSourceTestSource();
        var input = Input(source, GrannyModelSourceFixture.Encode(model));
        var selected = source.Add("clips/idle.grn", GrannyModelSourceFixture.Encode(clip), "chosen");
        var other = source.Add("clips/idle.grn", [0xff], "other");
        var options = external ? GrannyConversionSelection.CaptureOptions(false, "./clips/idle.grn", "chosen")
            : GrannyConversionSelection.CaptureOptions(true, null, null);
        var restRequest = ModelWorkflow.CreateInspectionRequest(input, null, cancellationToken: TestContext.Current.CancellationToken);
        var selectedRequest = ModelWorkflow.CreateInspectionRequest(input, null, readerOptions: options,
            cancellationToken: TestContext.Current.CancellationToken);
        var operation = new ModelInfoOperation(ModelWorkflow.CreateReaders(), new ModelWriterRegistry([]),
            new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024)));

        var rest = await operation.ExecuteAsync(restRequest, TestContext.Current.CancellationToken);
        var animated = await operation.ExecuteAsync(selectedRequest, TestContext.Current.CancellationToken);

        Assert.True(rest.Status == ModelInfoStatus.Completed, rest.Reason);
        Assert.True(animated.Status == ModelInfoStatus.Completed, animated.Reason);
        Assert.Equal(0, rest.Document!.NumAnimations);
        Assert.Equal(1, animated.Document!.NumAnimations);
        Assert.Equal(3, animated.Document.Vertices);
        Assert.Equal(input.Source.Reference, animated.Coverage!.Source);
        Assert.Equal(external ? 1 : 0, source.Opened.Count(reference => reference == selected.Reference));
        Assert.DoesNotContain(other.Reference, source.Opened);
        Assert.False(source.Disposed);
        Assert.Null(animated.UnretiredInput);
        Assert.Null(animated.UnretiredCache);
        Assert.Null(animated.CleanupFailure);
    }

    /// <summary>Capture cancellation and invalid option ownership fail without opening input or creating decoder work.</summary>
    [Fact]
    public async Task CaptureRejectsCanceledOrSeparatelyOwnedOptions()
    {
        await using var source = new GrannyModelSourceTestSource();
        var input = Input(source, []);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => ModelWorkflow.CreateInspectionRequest(input, null,
            cancellationToken: canceled.Token));
        Assert.Throws<ArgumentException>(() => ModelWorkflow.CreateInspectionRequest(input, null,
            readerOptions: new Dictionary<string, string> { [AseModelUnits.OptionName] = "1" },
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(source.Opened);
    }

    /// <summary>Registers an original model occurrence without opening a file or creating another source owner.</summary>
    /// <param name="source">The caller-owned synthetic retained source.</param>
    /// <param name="bytes">Complete model bytes, or empty metadata for capture-only checks.</param>
    /// <returns>An exact named input with independent source and display identities.</returns>
    private static ModelInputItem Input(GrannyModelSourceTestSource source, byte[] bytes) =>
        ModelInputItem.File(new ModelSourceItem(source, source.Add("models/body.grn", bytes, "model-entry")),
            Path.Combine(Path.GetTempPath(), "model-inspection-selection.grn"));
}
