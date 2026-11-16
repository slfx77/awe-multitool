// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises checked source capture and real Shared conversion independently of mutable preview selection.</summary>
public sealed class CheckedModelConversionTests
{
    private static readonly byte[] CompanionBytes = [3, 1, 4];

    /// <summary>Original duplicate signed IDs and names remain separate ordinal inputs while overlapping checks export once.</summary>
    [Fact]
    public async Task DuplicateShapesRetainContainerIdentityAndDistinctDestinations()
    {
        var token = TestContext.Current.CancellationToken;
        using var canvas = new OmtThumbnailFixture();
        var bytes = DuplicateContainer(canvas.Payload);
        var path = await WriteAsync(canvas.Root, "sub/repeated.omt", bytes, token);
        var directory = OmtFile.ReadStrict(bytes, token);
        Assert.Equal(directory.SourceEntries[0].Id, directory.SourceEntries[1].Id);
        Assert.Equal(-7, directory.SourceEntries[0].Id);
        Assert.Equal(directory.SourceEntries[0].Name, directory.SourceEntries[1].Name);
        await using var original = new FolderAssetSource(canvas.Root);
        await using var source = new CheckedModelConversionSource(original);
        var first = Shape(path, 0);
        var second = Shape(path, 1);

        var inputs = CheckedModelConversion.Capture(source, canvas.Root, [first, second, first], token);

        Assert.Equal(2, inputs.Count);
        Assert.NotEqual(inputs[0].Source.Reference, inputs[1].Source.Reference);
        for (var index = 0; index < inputs.Count; index++)
        {
            var item = inputs[index];
            Assert.Same(source, item.Source.Source);
            Assert.True(item.ExplicitlyNamed);
            Assert.Equal(path, item.PhysicalInputPath);
            Assert.Equal(canvas.Root, item.InputDirectory);
            Assert.Equal("sub/repeated.omt", item.RelativePath);
            Assert.Equal(item.RelativePath, item.Source.Reference.Path);
            Assert.Equal("omt-shape:" + index, item.Source.Reference.OccurrenceId);
            Assert.Equal("sub/repeated.shape-" + index + ".omt", item.OutputRelativePath);
            Assert.Equal(index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Assert.Single(item.ReaderOptions).Value);
            Assert.True(item.ReaderOptions.ContainsKey(OmtModelSelection.OptionName));
            await using var stream = await item.Source.OpenReadAsync(token);
            var reopened = new byte[bytes.Length];
            await stream.ReadExactlyAsync(reopened, token);
            Assert.Equal(bytes, reopened);
            Assert.Equal(-1, stream.ReadByte());
        }
    }

    /// <summary>Each Granny row captures its own explicit animation choice and loose inputs preserve their relative paths.</summary>
    [Fact]
    public async Task ReaderOptionsComeFromEachCheckedRequest()
    {
        using var output = new ModelExportTestDirectory();
        Directory.CreateDirectory(output.Root);
        await using var original = new FolderAssetSource(output.Root);
        await using var source = new CheckedModelConversionSource(original);
        ModelPreviewRequest[] selected =
        [
            new(ModelSource.Granny1, Path.Combine(output.Root, "own.grn"), "same", AnimateOwnAnimation: true),
            new(ModelSource.Granny2, Path.Combine(output.Root, "sub", "actor.gr2"), "same",
                AnimationPath: Path.Combine(output.Root, "clips", "idle.gr2")),
            new(ModelSource.Granny1, Path.Combine(output.Root, "bind.grn"), "same"),
            new(ModelSource.Ase, Path.Combine(output.Root, "sub", "mesh.ase"), "same")
        ];

        var inputs = CheckedModelConversion.Capture(source, output.Root, selected, TestContext.Current.CancellationToken);
        selected[0] = selected[0] with { AnimateOwnAnimation = false };
        selected[1] = selected[1] with { AnimationPath = Path.Combine(output.Root, "clips", "other.gr2") };

        Assert.Equal("true", inputs[0].ReaderOptions[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Single(inputs[0].ReaderOptions);
        Assert.Equal("false", inputs[1].ReaderOptions[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Equal("./clips/idle.gr2", inputs[1].ReaderOptions[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal(2, inputs[1].ReaderOptions.Count);
        Assert.Equal("false", inputs[2].ReaderOptions[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Single(inputs[2].ReaderOptions);
        Assert.Empty(inputs[3].ReaderOptions);
        Assert.Equal("sub/actor.gr2", inputs[1].RelativePath);
        Assert.Equal("sub/mesh.ase", inputs[3].RelativePath);
        Assert.All(inputs, item =>
        {
            Assert.Null(item.Source.Reference.OccurrenceId);
            Assert.Null(item.OutputRelativePath);
            Assert.True(item.ExplicitlyNamed);
        });
    }

    /// <summary>The borrowing adapter refuses unregistered or foreign occurrences and never disposes its original source.</summary>
    [Fact]
    public async Task ForgedOccurrencesNeverFallBackAndBorrowedOwnershipSurvives()
    {
        var token = TestContext.Current.CancellationToken;
        await using var original = new AseSourceAppearanceFixture();
        var entry = original.Add("companions/palette.bin", CompanionBytes);
        var source = new CheckedModelConversionSource(original);
        try
        {
            var entries = new List<AssetEntry>();
            await foreach (var item in source.EnumerateAsync("companions", token)) entries.Add(item);
            Assert.Same(entry, Assert.Single(entries));
            await Assert.ThrowsAsync<ArgumentException>(async () =>
            {
                await using var unexpected = await source.OpenReadAsync(
                    new AssetReference(source.Id, entry.Reference.Path, "omt-shape:0"), token);
            });
            await Assert.ThrowsAsync<ArgumentException>(async () =>
            {
                await using var unexpected = await source.OpenReadAsync(
                    new AssetReference("foreign", entry.Reference.Path), token);
            });
            Assert.Empty(original.Opened);
            await using var opened = await source.OpenReadAsync(entry.Reference, token);
            Assert.Equal(3, opened.ReadByte());
        }
        finally { await source.DisposeAsync(); }

        Assert.False(original.Disposed);
        Assert.True(Assert.Single(original.Opened).Stream.Disposed);
        await using var reopened = await original.OpenReadAsync(entry.Reference, token);
        Assert.Equal(3, reopened.ReadByte());
    }

    /// <summary>Ambiguous shape selection and conflicting aliases fail before a conversion can choose an arbitrary model.</summary>
    [Fact]
    public async Task MissingOrdinalsAndConflictingAliasesAreRejected()
    {
        using var output = new ModelExportTestDirectory();
        Directory.CreateDirectory(output.Root);
        await using var original = new FolderAssetSource(output.Root);
        await using var source = new CheckedModelConversionSource(original);
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(output.Root, "source.omt");
        Assert.Throws<ArgumentException>(() => CheckedModelConversion.Capture(source, output.Root,
            [new(ModelSource.Shape, path, "same", ChunkId: -7)], token));
        var own = new ModelPreviewRequest(ModelSource.Granny1, Path.Combine(output.Root, "source.grn"), "same",
            AnimateOwnAnimation: true);
        Assert.Throws<ArgumentException>(() => CheckedModelConversion.Capture(source, output.Root,
            [own, own with { AnimateOwnAnimation = false }], token));
    }

    /// <summary>A pre-canceled selection or read performs no payload work and retains the borrowed source.</summary>
    [Fact]
    public async Task CancellationPreventsCaptureAndSourceReads()
    {
        using var output = new ModelExportTestDirectory();
        await using var original = new AseSourceAppearanceFixture();
        var entry = original.Add("source.ase", AseSourceAppearanceFixture.Ase(false));
        await using var source = new CheckedModelConversionSource(original);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();

        Assert.ThrowsAny<OperationCanceledException>(() => CheckedModelConversion.Capture(source, output.Root,
            [new(ModelSource.Ase, Path.Combine(output.Root, "source.ase"), "source")], cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.OpenReadAsync(entry.Reference, cancellation.Token).AsTask());

        Assert.Empty(original.Opened);
        Assert.Equal(0, original.Enumerations);
        Assert.False(original.Disposed);
    }

    /// <summary>A real mixed batch keeps valid ASE and exact OMT outputs around an invalid checked model.</summary>
    [Fact]
    public async Task MixedCheckedModelsKeepSuccessfulGeometryAroundOneFailure()
    {
        var token = TestContext.Current.CancellationToken;
        using var canvas = new OmtThumbnailFixture();
        using var output = new ModelExportTestDirectory();
        var container = await WriteAsync(canvas.Root, "sub/repeated.omt", DuplicateContainer(canvas.Payload), token);
        // Keep the valid source self-contained: an untextured ASE examines sibling donors,
        // so placing the intentionally malformed ASE beside it would fail both reads.
        var aseText = AseSourceAppearanceFixture.Ase(true);
        var ase = await WriteAsync(canvas.Root, "sub/valid.ase", System.Text.Encoding.UTF8.GetBytes(aseText), token);
        var invalid = await WriteAsync(canvas.Root, "sub/invalid.ase", System.Text.Encoding.UTF8.GetBytes(
            aseText.Replace("*MESH_NUMVERTEX 4", "*MESH_NUMVERTEX 5", StringComparison.Ordinal)), token);
        await using var original = new FolderAssetSource(canvas.Root);
        await using var source = new CheckedModelConversionSource(original);
        var first = Shape(container, 0);
        var inputs = CheckedModelConversion.Capture(source, canvas.Root,
            [new(ModelSource.Ase, ase, "valid"), new(ModelSource.Ase, invalid, "invalid"),
                first, Shape(container, 1), first], token);
        var request = ModelWorkflow.CreateConversionRequest(inputs, output.Root, new ModelConvertOptions("glb"), 1,
            cancellationToken: token);

        var result = await ModelWorkflow.ConvertAsync(request, ModelWorkflowTestMemory.CreateGate(), token);
        await ModelWorkflow.RetireReturnedResourcesAsync(result);

        Assert.True(result.Plan.CanExecute);
        Assert.Equal(1, result.ExitCode);
        Assert.False(result.Canceled);
        Assert.False(result.MemoryStopped);
        Assert.Equal(4, result.Items.Count);
        var failed = Assert.Single(result.Items, item => item.Outcome == ModelItemOutcome.Failed);
        Assert.Equal("sub/invalid.ase", failed.Item.Input.RelativePath);
        Assert.NotEmpty(failed.Reason!);
        Assert.False(File.Exists(failed.Item.OutputPath));
        foreach (var item in result.Items.Where(item => item != failed))
        {
            Assert.True(item.Outcome == ModelItemOutcome.Converted, item.Reason);
            Assert.Null(item.UnretiredInput);
            Assert.Null(item.UnretiredCache);
            Assert.Null(item.CleanupFailure);
            var saved = ModelRoot.Load(item.Item.OutputPath!);
            var primitive = Assert.Single(Assert.Single(saved.LogicalMeshes).Primitives);
            var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
            Assert.Equal(3, primitive.GetIndexAccessor().Count);
            var ordinal = item.Item.Input.Source.Reference.OccurrenceId;
            if (ordinal is not null)
            {
                var expected = ordinal == "omt-shape:0" ? new Vector3(1, 2, 6) : new Vector3(9, 2, 6);
                Assert.Equal(expected, positions[0]);
                var logical = item.Item.Input.OutputRelativePath!;
                Assert.Equal(Path.Combine(output.Root, Path.ChangeExtension(logical, ".glb")
                    .Replace('/', Path.DirectorySeparatorChar)), item.Item.OutputPath);
            }
        }
        Assert.Equal(3, Directory.GetFiles(output.Root, "*.glb", SearchOption.AllDirectories).Length);
    }

    /// <summary>A checked format outside the source registry reports failure instead of an apparently successful empty batch.</summary>
    [Fact]
    public async Task UnregisteredCheckedGlbRemainsAnExplicitInputFailure()
    {
        var token = TestContext.Current.CancellationToken;
        using var input = new ModelExportTestDirectory();
        using var output = new ModelExportTestDirectory();
        Directory.CreateDirectory(input.Root);
        var path = Path.Combine(input.Root, "existing.glb");
        ModelRoot.CreateModel().SaveGLB(path);
        await using var original = new FolderAssetSource(input.Root);
        await using var source = new CheckedModelConversionSource(original);
        var inputs = CheckedModelConversion.Capture(source, input.Root, [new(ModelSource.Glb, path, "existing")], token);
        var request = ModelWorkflow.CreateConversionRequest(inputs, output.Root, new ModelConvertOptions("glb"), 1,
            cancellationToken: token);

        var result = await ModelWorkflow.ConvertAsync(request, token);
        await ModelWorkflow.RetireReturnedResourcesAsync(result);

        Assert.True(Assert.Single(inputs).ExplicitlyNamed);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal(ModelItemOutcome.NotAModel, Assert.Single(result.Items).Outcome);
        Assert.False(Directory.Exists(output.Root));
        Assert.True(File.Exists(path));
    }

    /// <summary>Creates a captured shape with identical legacy ID and label, distinguished only by its original ordinal.</summary>
    private static ModelPreviewRequest Shape(string path, int ordinal) =>
        new(ModelSource.Shape, path, "repeated", ChunkId: -7, OmtDirectoryOrdinal: ordinal);

    /// <summary>Authors duplicate directory identities with visibly different geometry, leaving all material and image links intact.</summary>
    private static byte[] DuplicateContainer(byte[] canvas)
    {
        var bytes = OmtNativePreviewAdmissionTests.Container(canvas);
        var directoryOffset = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(4));
        var firstRecord = directoryOffset + 12;
        var secondRecord = firstRecord + 13 + bytes[firstRecord + 12];
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(firstRecord), -7);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(secondRecord), -7);
        var secondShape = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(secondRecord + 4));
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(secondShape + 50), 9);
        return bytes;
    }

    /// <summary>Writes only a generated tiny fixture beneath its existing owner root.</summary>
    private static async Task<string> WriteAsync(string root, string relativePath, byte[] bytes, CancellationToken token)
    {
        var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, bytes, token);
        return path;
    }
}
