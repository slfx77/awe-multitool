// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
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
        if (external)
        {
            model = WithRootIdentity(model);
            clip = WithRootIdentity(clip);
            Assert.Equal(1u, Assert.Single(Assert.IsType<GrnClip>(GrnAnimation.Decode(clip, "fixture")).Tracks).CurveType);
        }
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

    /// <summary>Adds one authored root identity to the model or clip, with an explicit file-local track reference.</summary>
    /// <param name="file">The synthetic one-bone model or one-track animation to copy.</param>
    /// <returns>A complete identity tree used by the production external-animation binder.</returns>
    private static GrannyFile WithRootIdentity(GrannyFile file)
    {
        ReadOnlySpan<byte> names = "__ObjectName\0root\0"u8;
        var strings = new byte[8 + names.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(strings, 2);
        BinaryPrimitives.WriteUInt32LittleEndian(strings.AsSpan(4), (uint)names.Length);
        names.CopyTo(strings.AsSpan(8));
        var records = new List<GrannyRecord>
        {
            IdentityRecord(0x0200, strings),
            IdentityRecord(0x0507, descendants: 2), IdentityRecord(0x0505, descendants: 1),
            IdentityRecord(0x0506, GrnModelBuilderTests.BonePayload(0)),
            IdentityRecord(0x0c08, Words(1)), IdentityRecord(0x0c02, Words(1)),
            IdentityRecord(0x0b01, descendants: 2), IdentityRecord(0x0b00, descendants: 1),
            IdentityRecord(0x0f04, Words(1)), IdentityRecord(0x0f03, descendants: 3),
            IdentityRecord(0x0f00, descendants: 2), IdentityRecord(0x0f01, Words(0), 1),
            IdentityRecord(0x0f02, Words(0, 1))
        };
        foreach (var record in file.Body!.Records)
        {
            if (record.Code == 0x0506) continue;
            if (record.Code == 0x1204)
            {
                var payload = record.Payload.ToArray();
                BinaryPrimitives.WriteUInt32LittleEndian(payload, 1);
                // External preparation uses the qualified type-one native SRT factory, not the legacy fixture's zero default.
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(2 * sizeof(uint)), 1);
                records.Add(IdentityRecord(0x1204, payload, record.DescendantCount));
            }
            else records.Add(record);
        }
        return new GrannyFile
        {
            Name = file.Name,
            Sections = [new GrannySection { Tag = GrannyFile.BodySectionTag, Records = records }]
        };
    }

    /// <summary>Creates one original-layout reference record without sharing mutable payload changes.</summary>
    /// <param name="code">The source tag code.</param><param name="payload">Owned bytes, or an empty structural record.</param>
    /// <param name="descendants">The count of following records in this subtree.</param><returns>The encoded record.</returns>
    private static GrannyRecord IdentityRecord(uint code, byte[]? payload = null, int descendants = 0) =>
        new() { Tag = 0xca5e0000 | code, Payload = payload ?? [], DescendantCount = descendants };

    /// <summary>Encodes the fixture's authored one-based references in little-endian order.</summary>
    /// <param name="values">The exact source words.</param><returns>Owned encoded references.</returns>
    private static byte[] Words(params uint[] values)
    {
        var result = new byte[values.Length * sizeof(uint)];
        for (var index = 0; index < values.Length; index++)
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(index * sizeof(uint)), values[index]);
        return result;
    }

    /// <summary>Registers an original model occurrence without opening a file or creating another source owner.</summary>
    /// <param name="source">The caller-owned synthetic retained source.</param>
    /// <param name="bytes">Complete model bytes, or empty metadata for capture-only checks.</param>
    /// <returns>An exact named input with independent source and display identities.</returns>
    private static ModelInputItem Input(GrannyModelSourceTestSource source, byte[] bytes) =>
        ModelInputItem.File(new ModelSourceItem(source, source.Add("models/body.grn", bytes, "model-entry")),
            Path.Combine(Path.GetTempPath(), "model-inspection-selection.grn"));
}
