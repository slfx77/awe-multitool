// SPDX-License-Identifier: 0BSD

using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Mesh;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks explicit native own-clip loading independently of the unchanged legacy Granny 2 CLI contract.</summary>
public sealed class GrannyOwnAnimationLoaderTests
{
    /// <summary>Renaming a Granny 2 source cannot enable the compatibility capture path for its native own clips.</summary>
    /// <param name="extension">The source's filename extension; parsing remains authoritative.</param>
    [Theory]
    [InlineData(".grn")]
    [InlineData(".gr2")]
    public void NativeCaptureUsesParsedGeneration(string extension)
    {
        using var directory = new ModelExportTestDirectory();
        var original = WriteModel(directory, ModelBytes(1));
        var path = Path.ChangeExtension(original, extension);
        if (path != original) File.Move(original, path);
        var prepared = GrannyModelLoader.LoadPrepared(path, animateOwnAnimation: true,
            cancellationToken: TestContext.Current.CancellationToken);
        var scene = Assert.IsType<ModelDocument>(prepared!.SharedScene);
        var own = new CaptureCommand.CaptureAnimation(true, null, 0);
        Assert.Equal(CaptureCommand.NativeRenderer,
            CaptureCommand.ResolvePreparedRenderer(CaptureCommand.AutoRenderer, scene, own));
        Assert.Throws<NotSupportedException>(() =>
            CaptureCommand.ResolvePreparedRenderer(CaptureCommand.WebRenderer, scene, own));
        Assert.Equal(CaptureCommand.WebRenderer,
            CaptureCommand.ResolvePreparedRenderer(CaptureCommand.WebRenderer, scene, own with { AnimateOwn = false }));
    }

    /// <summary>Own clips retain exact raw tracks and original ordinals, survive source retirement and replay without an export.</summary>
    /// <param name="clipCount">The independently retained original clip count, including repeated source references.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void NativeOwnClipsRetainSourceAndReplay(int clipCount)
    {
        using var directory = new ModelExportTestDirectory();
        var path = WriteModel(directory, ModelBytes(clipCount));
        var token = TestContext.Current.CancellationToken;
        var info = GrannyModelLoader.Inspect(path, token);
        Assert.True(info.IsGranny2 && info.HasModel && info.HasOwnAnimation);
        var rest = Assert.IsType<ModelPreviewPreparation>(GrannyModelLoader.LoadPrepared(path, cancellationToken: token));
        Assert.Empty(Assert.IsType<ModelDocument>(rest.SharedScene).Animations);
        var prepared = Assert.IsType<ModelPreviewPreparation>(GrannyModelLoader.LoadPrepared(path,
            animateOwnAnimation: true, cancellationToken: token));
        Assert.Null(prepared.Document);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(Path.GetFullPath(path), scene.SourceIdentity);
        Assert.Equal(clipCount, scene.Animations.Count);
        using var extras = JsonDocument.Parse(scene.ExtrasJson!);
        Assert.False(extras.RootElement.TryGetProperty("aweAnimationSource", out _));
        var container = Assert.Single(scene.NativeStates, static state => state.Kind == "awt.gr2.appearance-container");
        using var provenance = JsonDocument.Parse(container.PayloadJson);
        Assert.Equal("model", provenance.RootElement.GetProperty("role").GetString());
        Assert.Equal(Path.GetFullPath(path), provenance.RootElement.GetProperty("sourceIdentity").GetString());
        for (var clip = 0; clip < clipCount; clip++)
        {
            var animation = scene.Animations[clip];
            Assert.Equal(2, animation.DurationSeconds);
            Assert.Empty(animation.TransformTracks);
            var track = Assert.Single(animation.MatrixTracks);
            var curve = Assert.IsType<SceneGranny2SrtCurve>(track.Granny2Srt);
            Assert.Equal(Vector3.Zero, curve.SampleFrame(0, token).Transform.Translation);
            Assert.Equal(new Vector3(4, 0, 0), curve.SampleFrame(2, token).Transform.Translation);
            using var identity = JsonDocument.Parse(animation.ExtrasJson!);
            Assert.Equal(clip, identity.RootElement.GetProperty("aweGr2SourceClip").GetInt32());
        }
        File.Delete(path);
        var evaluator = ScenePoseEvaluator.CreateSourceSpace(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateClip(pose, clipCount - 1, 0, token);
        var first = pose.GetWorldPositions(0).ToArray();
        evaluator.EvaluateClip(pose, clipCount - 1, 2, token);
        Assert.False(first.SequenceEqual(pose.GetWorldPositions(0).ToArray()));
        evaluator.EvaluateClip(pose, clipCount - 1, 0, token);
        Assert.Equal(first, pose.GetWorldPositions(0).ToArray());
    }

    /// <summary>The new native capability does not change public legacy loading or Granny-command conversion.</summary>
    [Fact]
    public void LegacyOwnGranny2SelectionStillRefuses()
    {
        using var directory = new ModelExportTestDirectory();
        var path = WriteModel(directory, ModelBytes(1));
        var token = TestContext.Current.CancellationToken;
        var textures = new GrannyTextureLibrary(directory.Root);
        Assert.Throws<ArgumentException>(() => GrannyModelLoader.Load(path, textures,
            animateOwnAnimation: true, cancellationToken: token));
        Assert.Throws<InvalidDataException>(() => GrannyModelLoader.LoadForConversion(path, textures,
            true, null, null, null, token));
        Assert.Throws<ArgumentException>(() => GrannyModelLoader.LoadPrepared(path, textures,
            animateOwnAnimation: true, animationPath: path, cancellationToken: token));
    }

    /// <summary>Inspection reads the declaration only; selection rejects absent clips or unsupported schemas without a bind-pose substitution.</summary>
    /// <param name="unsupportedSchema">Whether a declared clip has an unsupported Duration field instead of an empty root array.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrUnsupportedOwnClipsRefuse(bool unsupportedSchema)
    {
        using var directory = new ModelExportTestDirectory();
        var path = WriteModel(directory, ModelBytes(unsupportedSchema ? 1 : 0, unsupportedSchema: unsupportedSchema));
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(unsupportedSchema, GrannyModelLoader.Inspect(path, token).HasOwnAnimation);
        Assert.Throws<InvalidDataException>(() => GrannyModelLoader.LoadPrepared(path,
            animateOwnAnimation: true, cancellationToken: token));
    }

    /// <summary>A source admitted only by historical bind approximation cannot silently become an own-animation native preview.</summary>
    [Fact]
    public void LegacyFallbackCannotSatisfyNativeOwnSelection()
    {
        using var directory = new ModelExportTestDirectory();
        var path = WriteModel(directory, ModelBytes(1, singularBind: true));
        var token = TestContext.Current.CancellationToken;
        Assert.True(GrannyModelLoader.Inspect(path, token).HasOwnAnimation);
        var failure = Assert.Throws<NotSupportedException>(() => GrannyModelLoader.LoadPrepared(path,
            animateOwnAnimation: true, cancellationToken: token));
        Assert.Contains("complete native scene", failure.Message, StringComparison.Ordinal);
        Assert.Contains("no usable affine inverse", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>An incomplete or unknown declaration cannot receive a complete typed-own selection receipt.</summary>
    /// <param name="unknownDeclaration">Whether the original root array header has an unsupported declaration instead of two declared clips.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnSelectionRequiresExactDeclaredCount(bool unknownDeclaration)
    {
        var bytes = ModelBytes(2, unknownDeclaration: unknownDeclaration);
        var tree = Gr2TypeTree.Parse(Gr2Container.Parse(bytes, "own.gr2"));
        var token = TestContext.Current.CancellationToken;
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("own.gr2", bytes));
        using var stream = new MemoryStream(bytes, writable: false);
        await using var cache = new AseModelReadCache();
        var context = new ModelReadContext(item, stream, cache);
        var census = new List<ModelSourceElement>();
        Assert.Throws<InvalidDataException>(() => Gr2SourceAnimationSelection.Capture(tree, context, true, 1, census, token));
        Assert.Empty(census);
        Assert.NotNull(Gr2SourceAnimationSelection.Capture(tree, context, false, 0, census, token));
    }

    /// <summary>Writes only one synthetic input inside the existing disposable test owner.</summary>
    private static string WriteModel(ModelExportTestDirectory directory, byte[] bytes)
    {
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "own.gr2");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>Combines the existing bind-shear and root-placement fixtures using their retained encoded layouts.</summary>
    /// <param name="count">Zero, one or two declared original clip ordinals.</param>
    /// <param name="unsupportedSchema">Whether Duration uses an unsupported integer schema.</param>
    /// <param name="singularBind">Whether original binding requires the existing explicit legacy fallback.</param>
    /// <param name="unknownDeclaration">Whether the root uses an unsupported direct-array declaration.</param>
    /// <returns>Complete synthetic GR2 bytes; no imported game payload or source arithmetic is duplicated.</returns>
    private static byte[] ModelBytes(int count, bool unsupportedSchema = false, bool singularBind = false,
        bool unknownDeclaration = false)
    {
        var original = Gr2BindShearFixture.Create(true, Matrix4x4.Identity, singularBind: singularBind).File.Container.Sections[0];
        var clip = Gr2Container.Parse(Gr2RootPlacementFixture.Create(), "clip.gr2").Sections[0];
        var shift = original.Data.Length;
        var data = new byte[shift + clip.Data.Length];
        original.Data.Span.CopyTo(data);
        clip.Data.Span.CopyTo(data.AsSpan(shift));
        clip.Data.Span[..32].CopyTo(data.AsSpan(32));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(2056), count);
        if (unknownDeclaration) BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(32), (uint)Gr2MemberType.ReferenceToArray);
        if (unsupportedSchema) BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(shift + 96), (uint)Gr2MemberType.Int32);
        var relocations = original.Relocations.ToList();
        relocations.AddRange(clip.Relocations.Select(row => new Gr2Relocation(shift + row.SourceOffset,
            new Gr2Address(0, shift + row.Target.Offset))));
        foreach (var row in clip.Relocations.Where(static row => row.SourceOffset is 4 or 8))
            relocations.Add(new Gr2Relocation(32 + row.SourceOffset, new Gr2Address(0, shift + row.Target.Offset)));
        relocations.Add(new Gr2Relocation(2060, new Gr2Address(0, shift + 1040)));
        if (count > 1) relocations.Add(new Gr2Relocation(shift + 1044, new Gr2Address(0, shift + 1056)));
        return GrannyModelSourceFixture.Encode(Gr2TypeTree.Parse(new Gr2Container
        {
            Name = "own.gr2",
            HeaderSize = 0,
            HeaderFormat = 0,
            Version = 6,
            TotalSize = data.Length,
            Crc = 0,
            SectionArrayOffset = 0,
            RootTypeDefinition = new Gr2Address(0, 0),
            RootObject = new Gr2Address(0, 2048),
            TypeTag = 0x8000000b,
            ExtraTags = [0u, 0u, 0u, 0u],
            Sections = [new Gr2Section
            {
                Index = 0, Compression = Gr2Compression.None, DataOffset = 0, DataSize = data.Length,
                ExpandedDataSize = data.Length, Alignment = 4, First16Bit = data.Length, First8Bit = data.Length,
                RelocationsOffset = 0, Relocations = relocations, MarshallingOffset = 0, Marshalling = [], Data = data
            }]
        }));
    }
}
