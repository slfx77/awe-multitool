// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Compares direct sprite composition with real legacy level recipes and the existing Shared presentation clock.</summary>
public sealed class LevelSpriteCompositionTests
{
    private const float AtomPeriodMs = 16384f / 20f;

    /// <summary>Repeated recipes share quads while different tint and source occurrences retain independent images and samplers.</summary>
    [Fact]
    public void ComposedSpritesMatchLegacyAppearancePlacementAndRecipeIdentity()
    {
        using var fixture = new OmtThumbnailFixture();
        var path = WriteLevel(fixture, OrdinaryEntities());
        File.WriteAllBytes(Path.Combine(fixture.Root, "first.omt"), SpriteContainer(fixture.Payload, 1, 42));
        var other = fixture.Payload.ToArray();
        other[^1] ^= 0x40;
        File.WriteAllBytes(Path.Combine(fixture.Root, "second.omt"), SpriteContainer(other, 1, 42));
        var options = new LevelAssemblyOptions { IncludeSky = false, IncludeEntityMeshes = false };
        var token = TestContext.Current.CancellationToken;
        var legacy = LevelAssembler.Build(path, options, token);
        var result = LevelPreviewBuilder.PrepareComposed(path, null, null, options, cancellationToken: token);
        var sprites = Assert.Single(result.Composition!.Placements, map => map.Placement.Identity == "sprites").Placement.Model;

        Assert.Null(result.Preparation.Document);
        Assert.Empty(result.Warnings);
        Assert.Equal(legacy.Warnings, result.Warnings);
        Assert.Equal(4, result.SpriteCount);
        Assert.Equal(legacy.SpriteCount, result.SpriteCount);
        Assert.Equal(legacy.EntityCount, result.EntityCount);
        Assert.Equal(legacy.Document.TriangleCount, result.Preparation.Triangles);
        Assert.Equal(3, sprites.Meshes.Count);
        Assert.Equal(3, sprites.Images.Count);
        Assert.Equal(sprites.Nodes[0].MeshIndex, sprites.Nodes[1].MeshIndex);
        Assert.NotEqual(sprites.Nodes[0].MeshIndex, sprites.Nodes[2].MeshIndex);
        Assert.NotEqual(sprites.Nodes[0].MeshIndex, sprites.Nodes[3].MeshIndex);
        Assert.Equal(new Vector3(10, 30, -40), sprites.Nodes[0].LocalTransform.Translation);
        Assert.Equal(30, sprites.Nodes[0].LocalTransform.M11);
        Assert.Equal(20, sprites.Nodes[0].LocalTransform.M22);
        Assert.Equal(SceneAlphaMode.Mask, sprites.Materials[0].AlphaMode);
        Assert.Equal(SceneAlphaMode.Blend, sprites.Materials[1].AlphaMode);
        Assert.Equal(sprites.Images[0].CopyContent(), sprites.Images[1].CopyContent());
        Assert.False(sprites.Images[0].LegacyContent.SequenceEqual(sprites.Images[2].LegacyContent));
        Assert.Empty(sprites.Animations);
        CompareLegacySprites(legacy.Document, sprites, token);

        // No decoder, primary source or companion stream remains borrowed after publication.
        foreach (var file in new[] { path, Path.Combine(fixture.Root, "first.omt"), Path.Combine(fixture.Root, "second.omt") })
        {
            using var exclusive = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(exclusive.Length > 0);
        }
        SceneValidation.Validate(sprites, token);
    }

    /// <summary>Two equal pickups reuse all eight meshes while separate group identities retain exact period boundaries and reverse seeks.</summary>
    [Fact]
    public void ComposedAtomGroupsRetainFramesFacingAndAuthoredClock()
    {
        using var fixture = new OmtThumbnailFixture();
        var path = WriteLevel(fixture, AtomEntities());
        File.WriteAllBytes(Path.Combine(fixture.Root, "sprites.omt"), SpriteContainer(fixture.Payload, 8));
        var options = new LevelAssemblyOptions { IncludeSky = false, IncludeEntityMeshes = false };
        var token = TestContext.Current.CancellationToken;
        var legacy = LevelAssembler.Build(path, options, token);
        var result = LevelPreviewBuilder.PrepareComposed(path, null, null, options, cancellationToken: token);
        var map = Assert.Single(result.Composition!.Placements, value => value.Placement.Identity == "sprites");
        var sprites = map.Placement.Model;

        Assert.Equal(2, result.SpriteCount);
        Assert.Equal(legacy.SpriteCount, result.SpriteCount);
        Assert.Equal(legacy.Document.TriangleCount, result.Preparation.Triangles);
        Assert.Equal(16, sprites.Nodes.Count);
        Assert.Equal(8, sprites.Meshes.Count);
        Assert.Equal(8, sprites.Images.Count);
        Assert.Equal(sprites.Nodes[0].MeshIndex, sprites.Nodes[8].MeshIndex);
        Assert.Equal("0", sprites.Nodes[0].Presentation!.Flipbook!.GroupIdentity);
        Assert.Equal("1", sprites.Nodes[8].Presentation!.Flipbook!.GroupIdentity);
        Assert.All(sprites.Nodes, node => Assert.Equal(AtomPeriodMs / 1000d, node.Presentation!.Flipbook!.PeriodSeconds));
        var clip = Assert.Single(sprites.Animations);
        var period = (float)(AtomPeriodMs / 1000d);
        Assert.Equal(period, clip.DurationSeconds);
        Assert.Empty(clip.MorphTracks);
        Assert.Empty(clip.TransformTracks);
        Assert.Empty(clip.MatrixTracks);
        Assert.Single(result.Timeline!.Clips);
        CompareLegacySprites(legacy.Document, sprites, token);

        var document = result.Preparation.SharedScene!;
        var evaluator = new ScenePoseEvaluator(document, token);
        var pose = evaluator.CreateWorkspace(0, token);
        var presentation = new ScenePresentationWorkspace(document, 0, token);
        var camera = NativeModelPreviewAdmission.Frame(NativeModelPreviewAdmission.Measure(document, token), 1).CreateFrame(1, 1);
        (float Time, int Frame)[] samples =
        [
            (0, 0), (MathF.BitDecrement(period / 8), 0), (period / 8, 1),
            (period / 2, 4), (MathF.BitDecrement(period), 7), (period, 0), (period / 2, 4)
        ];
        foreach (var (time, frame) in samples)
        {
            evaluator.EvaluateLayers(pose, CaptureAnimationPolicy.CreateLayers(document, time, token), time, token);
            presentation.Update(pose, camera, token);
            for (var group = 0; group < 2; group++)
                for (var member = 0; member < 8; member++)
                    Assert.Equal(member == frame, presentation.IsVisible(map.NodeOffset + group * 8 + member));
        }
    }

    /// <summary>An absent source frame still prevents native publication instead of shrinking or renumbering the authored group.</summary>
    [Fact]
    public void IncompleteAtomGroupRemainsUnsupported()
    {
        using var fixture = new OmtThumbnailFixture();
        var path = WriteLevel(fixture, AtomEntities());
        File.WriteAllBytes(Path.Combine(fixture.Root, "sprites.omt"), SpriteContainer(fixture.Payload, 7));
        var options = new LevelAssemblyOptions { IncludeSky = false, IncludeEntityMeshes = false };
        var token = TestContext.Current.CancellationToken;
        var legacy = LevelAssembler.Build(path, options, token);

        Assert.Equal(2, legacy.SpriteCount);
        Assert.Contains(legacy.Warnings, warning => warning.Contains("chunk id 7", StringComparison.Ordinal));
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(legacy.Document, out _, out _, token));
        Assert.Throws<NotSupportedException>(() => LevelPreviewBuilder.PrepareComposed(path, null, null, options,
            cancellationToken: token));
    }

    /// <summary>The direct collector owns image bytes and observes cancellation at registration, placement and publication.</summary>
    [Fact]
    public void SpriteImageOwnershipAndCancellationRemainScoped()
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aKXQAAAAASUVORK5CYII=");
        var original = bytes.ToArray();
        var texture = new ModelTexture { Name = "source", PngBytes = bytes, Width = 1, Height = 1, SourceChunkId = 42 };
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var builder = new LevelSpriteSceneBuilder("sprites", fixture.Source.Path, cancellation.Token);
        var mesh = builder.AddQuad("sprite_source", texture, Vector4.One, ModelAlphaMode.Opaque);
        bytes[^1] ^= 1;
        builder.AddNode("sprite", mesh, Matrix4x4.Identity);
        var scene = builder.Complete()!;
        Assert.Equal(original, Assert.Single(scene.Images).CopyContent());

        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => builder.AddQuad("cancelled", texture, Vector4.One, ModelAlphaMode.Opaque));
        Assert.Throws<OperationCanceledException>(() => builder.AddNode("cancelled", mesh, Matrix4x4.Identity));
        Assert.Throws<OperationCanceledException>(() => builder.Complete());
        Assert.Equal(original, scene.Images[0].CopyContent());
    }

    /// <summary>Compares original sprite appearance and camera-facing transforms without relying on display-name uniqueness.</summary>
    private static void CompareLegacySprites(LegacyModelDocument legacy, ModelDocument direct, CancellationToken token)
    {
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(legacy, out var adapted, out var reason, token), reason);
        Assert.Equal(adapted.SourceFormat, direct.SourceFormat);
        Assert.Equal(adapted.Units, direct.Units);
        Assert.Equal(adapted.SourceBasis, direct.SourceBasis);
        var original = adapted.Nodes.Select((node, index) => (node, index))
            .Where(value => value.node.Presentation?.Billboard == SceneBillboardMode.AxialY).ToArray();
        Assert.Equal(original.Length, direct.Nodes.Count);
        var oldEvaluator = new ScenePoseEvaluator(adapted, token);
        var oldPose = oldEvaluator.CreateWorkspace(0, token);
        oldEvaluator.EvaluateRest(oldPose, token);
        var newEvaluator = new ScenePoseEvaluator(direct, token);
        var newPose = newEvaluator.CreateWorkspace(0, token);
        newEvaluator.EvaluateRest(newPose, token);
        var oldPresentation = new ScenePresentationWorkspace(adapted, 0, token);
        var newPresentation = new ScenePresentationWorkspace(direct, 0, token);
        var camera = NativeModelPreviewAdmission.Frame(NativeModelPreviewAdmission.Measure(adapted, token), 1).CreateFrame(1, 1);
        oldPresentation.Update(oldPose, camera, token);
        newPresentation.Update(newPose, camera, token);
        for (var index = 0; index < original.Length; index++)
        {
            var (oldNode, oldIndex) = original[index];
            var newNode = direct.Nodes[index];
            Assert.Equal(oldNode.Name, newNode.Name);
            Assert.Equal(oldNode.LocalTransform, newNode.LocalTransform);
            Assert.Equal(oldPresentation.GetWorldTransform(oldIndex), newPresentation.GetWorldTransform(index));
            Assert.Equal(oldNode.Presentation!.Billboard, newNode.Presentation!.Billboard);
            var oldPrimitive = Assert.Single(adapted.Meshes[oldNode.MeshIndex!.Value].Primitives);
            var newPrimitive = Assert.Single(direct.Meshes[newNode.MeshIndex!.Value].Primitives);
            Assert.Equal(oldPrimitive.Vertices, newPrimitive.Vertices);
            Assert.Equal(oldPrimitive.Indices, newPrimitive.Indices);
            Assert.Equal(oldPrimitive.ColorEncoding, newPrimitive.ColorEncoding);
            Assert.NotNull(oldPrimitive.MaterialIndex);
            Assert.NotNull(newPrimitive.MaterialIndex);
            var oldMaterial = adapted.Materials[oldPrimitive.MaterialIndex.Value];
            var newMaterial = direct.Materials[newPrimitive.MaterialIndex.Value];
            Assert.Equal(oldMaterial.BaseColor, newMaterial.BaseColor);
            Assert.Equal(oldMaterial.AlphaMode, newMaterial.AlphaMode);
            Assert.Equal(oldMaterial.AlphaCutoff, newMaterial.AlphaCutoff);
            Assert.Equal(oldMaterial.DoubleSided, newMaterial.DoubleSided);
            Assert.Equal(oldMaterial.Unlit, newMaterial.Unlit);
            var oldBinding = oldMaterial.Texture!.Value;
            var newBinding = newMaterial.Texture!.Value;
            var oldSampler = adapted.Samplers[oldBinding.SamplerIndex];
            var newSampler = direct.Samplers[newBinding.SamplerIndex];
            Assert.Equal(SceneTextureWrap.Repeat, newSampler.WrapU);
            Assert.Equal(oldSampler.WrapU, newSampler.WrapU);
            Assert.Equal(oldSampler.WrapV, newSampler.WrapV);
            Assert.Equal(oldSampler.MinFilter, newSampler.MinFilter);
            Assert.Equal(oldSampler.MagFilter, newSampler.MagFilter);
            Assert.Equal(oldBinding.TextureCoordinateSet, newBinding.TextureCoordinateSet);
            Assert.Equal(oldBinding.Transform, newBinding.Transform);
            var oldImage = adapted.Images[oldBinding.ImageIndex];
            var newImage = direct.Images[newBinding.ImageIndex];
            Assert.Equal(oldImage.Name, newImage.Name);
            Assert.Equal(oldImage.CopyContent(), newImage.CopyContent());
            Assert.Equal(oldImage.ExtrasJson, newImage.ExtrasJson);
        }
    }

    /// <summary>Writes an isolated real OMT level and GAM scenario using the existing triangle fixture.</summary>
    private static string WriteLevel(OmtThumbnailFixture fixture, byte[] entities)
    {
        var path = Path.Combine(fixture.Root, "fixture.omt");
        File.WriteAllBytes(path, OmtNativePreviewAdmissionTests.Container(fixture.Payload));
        File.WriteAllBytes(Path.ChangeExtension(path, ".gam"), entities);
        return path;
    }

    /// <summary>Writes equal, case-varied, differently tinted and same-labelled alternate-source sprite recipes.</summary>
    private static byte[] OrdinaryEntities() => Entities(4, (stream, index) =>
    {
        stream.Write("TEST"u8);
        Word(stream, 11);
        TextProperty(stream, "ObjectTag", "duplicate");
        TextProperty(stream, "SpriteDatabase", index switch
        {
            3 => "second.omt",
            1 => "FIRST.OMT",
            _ => "first.omt"
        });
        uint sum = 0;
        sum = unchecked(sum + NumericProperty(stream, "SpriteIndex", GamValueKind.Word, 42));
        sum = unchecked(sum + NumericProperty(stream, "SpriteSize", GamValueKind.Word, 20));
        sum = unchecked(sum + RealProperty(stream, "PositionX", 10 + 20 * index));
        sum = unchecked(sum + RealProperty(stream, "PositionY", 30));
        sum = unchecked(sum + RealProperty(stream, "PositionZ", 40));
        sum = unchecked(sum + RealProperty(stream, "Red", .2f));
        sum = unchecked(sum + RealProperty(stream, "Green", .3f));
        sum = unchecked(sum + RealProperty(stream, "Blue", .4f));
        sum = unchecked(sum + RealProperty(stream, "Alpha", index == 2 ? .25f : 1));
        Word(stream, sum);
    });

    /// <summary>Authors two equal pickup recipes with independent placement and flipbook group identity.</summary>
    private static byte[] AtomEntities() => Entities(2, (stream, index) =>
    {
        stream.Write("3NEU"u8);
        Word(stream, 5);
        TextProperty(stream, "ObjectTag", "atom");
        uint sum = NumericProperty(stream, "SpriteSize", GamValueKind.Word, 20);
        sum = unchecked(sum + RealProperty(stream, "PositionX", 10 + 40 * index));
        sum = unchecked(sum + RealProperty(stream, "PositionY", 30));
        sum = unchecked(sum + RealProperty(stream, "PositionZ", 40));
        Word(stream, sum);
    });

    /// <summary>Encodes original GAM record framing independently of the production parser.</summary>
    private static byte[] Entities(int count, Action<Stream, int> write)
    {
        using var stream = new MemoryStream();
        stream.Write("TEST"u8);
        Word(stream, checked((uint)count));
        for (var index = 0; index < count; index++) write(stream, index);
        return stream.ToArray();
    }

    /// <summary>Encodes equal-labelled canvases with distinct chunk ids in a real version-two OMT directory.</summary>
    private static byte[] SpriteContainer(byte[] payload, int count, int firstId = 0)
    {
        using var stream = new MemoryStream();
        stream.Write("0MF2"u8);
        Word(stream, 0);
        for (var index = 0; index < count; index++) stream.Write(payload);
        var directory = checked((uint)stream.Position);
        Word(stream, 1);
        stream.Write("Canv"u8);
        Word(stream, checked((uint)count));
        for (var index = 0; index < count; index++)
        {
            Word(stream, checked((uint)(firstId + index)));
            Word(stream, checked((uint)(8 + index * payload.Length)));
            Word(stream, checked((uint)payload.Length));
            ShortText(stream, "same canvas label");
        }
        Word(stream, 0);
        var bytes = stream.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), directory);
        return bytes;
    }

    /// <summary>Writes both stored lengths of an original GAM string property.</summary>
    private static void TextProperty(Stream stream, string name, string value)
    {
        ShortText(stream, name);
        Word(stream, (uint)GamValueKind.Text);
        Word(stream, checked((uint)value.Length));
        ShortText(stream, value);
    }

    /// <summary>Writes a real property's original bits and returns its checksum contribution.</summary>
    private static uint RealProperty(Stream stream, string name, float value) =>
        NumericProperty(stream, name, GamValueKind.Real, BitConverter.SingleToUInt32Bits(value));

    /// <summary>Writes one four-byte original property and returns its checksum contribution.</summary>
    private static uint NumericProperty(Stream stream, string name, GamValueKind kind, uint value)
    {
        ShortText(stream, name);
        Word(stream, (uint)kind);
        Word(stream, 4);
        Word(stream, value);
        return value;
    }

    /// <summary>Writes one byte-counted ASCII label.</summary>
    private static void ShortText(Stream stream, string value)
    {
        stream.WriteByte(checked((byte)value.Length));
        stream.Write(Encoding.ASCII.GetBytes(value));
    }

    /// <summary>Writes one independent big-endian source word.</summary>
    private static void Word(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
