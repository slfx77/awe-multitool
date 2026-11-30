// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks direct Granny 1 appearance against independently built legacy geometry, bindings and sampled animation.</summary>
public sealed class GrnModelAppearanceBuilderTests
{
    private const string SourceIdentity = "fixture:models/body.grn/occurrence:3";
    private const string AnimationIdentity = "fixture:animations/idle.grn/occurrence:7";
    private static readonly int[] Palette = [5, 3, 1, 4, 2, 0];
    private static readonly float[] SampleTimes = [0, .5f, 1, 0];
    private static readonly Vector3[] Triangle = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY];

    /// <summary>Every positive influence survives palette mapping, including weights beyond the historical four-slot projection.</summary>
    [Fact]
    public void CompleteInfluencesRetainEveryMappedBone()
    {
        var source = FullInfluenceModel();
        var original = Payloads(source);
        var expected = Legacy(FullInfluenceModel());
        var actual = Build(source);
        AssertAppearance(expected, actual);
        var skin = Assert.Single(actual.Meshes[0].Primitives).SkinInfluences!;
        Assert.Equal(6, skin.InfluencesPerVertex);
        for (var vertex = 0; vertex < 3; vertex++)
        {
            for (var slot = 0; slot < Palette.Length; slot++)
            {
                Assert.Equal(Palette[slot], skin.JointIndices[vertex * Palette.Length + slot]);
                Assert.Equal((slot + 1) / 21f, skin.Weights[vertex * Palette.Length + slot], 6);
            }
        }
        AssertPayloads(original, source);
        ClearPayloads(source);
        AssertAppearance(expected, actual);
        AssertPose(expected, actual, null);
    }

    /// <summary>Parent order and authored off-diagonal bind terms remain exact instead of using legacy export's diagonal approximation.</summary>
    [Fact]
    public void ForwardParentHierarchyKeepsAuthoredBindShear()
    {
        var child = GrnModelBuilderTests.BonePayload(1);
        BinaryPrimitives.WriteSingleLittleEndian(child.AsSpan(8), 2);
        var parent = BoneWithShear(1, .5f);
        var source = GrnModelBuilderTests.BoneModel([child, parent]);
        var original = Payloads(source);
        var expected = Legacy(Copy(source));
        var actual = Build(source);
        AssertAppearance(expected, actual);
        var skin = Assert.Single(actual.Skins);
        Assert.Equal(.5f, actual.Nodes[skin.JointNodeIndices[1]].LocalTransform.M21);
        Assert.Equal(-.5f, skin.InverseBindMatrices[1].M21);
        Assert.Equal(-2f, skin.InverseBindMatrices[0].M42);
        Assert.Contains(0, actual.Nodes[skin.JointNodeIndices[1]].Children);
        AssertPose(expected, actual, null);
        AssertPayloads(original, source);
    }

    /// <summary>Full scale/shear tracks retain source interpolation and replay without accumulating deformation.</summary>
    /// <param name="degree">The supported stored scale/shear degree.</param>
    /// <param name="midpointShear">The independently expected deformation after the original inverse bind.</param>
    [Theory]
    [InlineData(0u, 1f)]
    [InlineData(1u, .5f)]
    public void MatrixAnimationPreservesBindShearAndSeekReplay(uint degree, float midpointShear)
    {
        var first = Matrix4x4.Identity;
        first.M21 = .5f;
        var last = first;
        last.M21 = 1.5f;
        var animation = GrnScaleShearAnimationTests.Source(degree, first, last);
        var source = GrnModelBuilderTests.BoneModel([BoneWithShear(0, .5f)], animation);
        var original = Payloads(source);
        var expected = Legacy(Copy(source), animate: true);
        var actual = Build(source, animate: true);
        AssertAppearance(expected, actual);
        var track = Assert.Single(Assert.Single(actual.Animations).MatrixTracks);
        Assert.Equal(new[] { first, last }, track.Matrices);
        Assert.Null(actual.Nodes[track.NodeIndex].LocalTrs);
        AssertPoseReplay(expected, actual);
        var midpoint = Positions(actual, .5f);
        Assert.Contains(midpoint, point => Vector3.Distance(point, new Vector3(midpointShear, 0, -1)) < .0001f);
        AssertPayloads(original, source);
        ClearPayloads(source);
        AssertPoseReplay(expected, actual);
    }

    /// <summary>An unqualified external factory retains exact legacy binding and provenance through the explicit preview fallback.</summary>
    [Fact]
    public void ExternalAnimationKeepsModelAndClipIdentities()
    {
        var source = WithIdentity(GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]), 1);
        var last = Matrix4x4.Identity;
        last.M21 = .75f;
        var clip = GrnScaleShearAnimationTests.Source(1, Matrix4x4.Identity, last);
        var track = clip.Body!.Records[0].Payload.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(track, 2);
        var animation = WithIdentity(GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)],
            File([Record(0x1204, track)], "idle.grn")), 2, "idle.grn");
        var modelBytes = Payloads(source);
        var animationBytes = Payloads(animation);
        var legacy = GrnModelBuilder.Build(Copy(source), Copy(animation), "model",
            sourceIdentity: SourceIdentity, animationSourceIdentity: AnimationIdentity);
        var expectedLegacy = Assert.IsType<LegacyModelDocument>(legacy);
        Assert.False(NativeModelPreviewAdmission.TryAdapt(expectedLegacy, out var rejectedExpected,
            out var expectedNativeReason, TestContext.Current.CancellationToken));
        Assert.Null(rejectedExpected);
        Assert.Contains("type-0", expectedNativeReason!, StringComparison.Ordinal);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForExport(expectedLegacy, true, out var expectedProjection,
            out var expectedLimitation, TestContext.Current.CancellationToken, discloseNativeLimitations: true), expectedLimitation);
        var expected = Assert.IsType<ModelDocument>(expectedProjection);
        // This original fixture declares factory zero. Preserve its compatibility assertions without
        // presenting that unqualified factory as the measured native type-one SRT implementation.
        var prepared = Assert.IsType<ModelPreviewPreparation>(GrnModelAppearanceBuilder.Prepare(source, animation, "model",
            resolveTexture: null, animate: false, sourceIdentity: SourceIdentity, animationSourceIdentity: AnimationIdentity,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(prepared.SharedScene);
        var retained = Assert.IsType<LegacyModelDocument>(prepared.Document);
        Assert.Contains(retained.NativePreviewLimitations, limitation => limitation.Contains("factory type 0", StringComparison.Ordinal));
        Assert.False(NativeModelPreviewAdmission.TryAdapt(retained, out var rejectedActual,
            out var actualNativeReason, TestContext.Current.CancellationToken));
        Assert.Null(rejectedActual);
        Assert.Contains("factory type 0", actualNativeReason!, StringComparison.Ordinal);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForExport(retained, true, out var projection, out var limitation,
            TestContext.Current.CancellationToken, discloseNativeLimitations: true), limitation);
        var actual = Assert.IsType<ModelDocument>(projection);
        AssertAppearance(expected, actual);
        Assert.Equal(SourceIdentity, actual.SourceIdentity);
        Assert.Equal(AnimationIdentity, retained.AnimationSourceIdentity);
        Assert.Equal("idle", Assert.Single(actual.Animations).Name);
        AssertPoseReplay(expected, actual);
        AssertPayloads(modelBytes, source);
        AssertPayloads(animationBytes, animation);
        ClearPayloads(source);
        ClearPayloads(animation);
        AssertAppearance(expected, actual);
        AssertPose(expected, actual, .5f);
    }

    /// <summary>Embedded pixels take precedence; resolved PNGs are copied and never retained as mutable callback-owned arrays.</summary>
    /// <param name="embedded">Whether the model has authoritative raw pixels instead of an external-only link.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TextureOwnershipPreservesEmbeddedAndExternalArt(bool embedded)
    {
        var source = TexturedModel(embedded);
        var original = Payloads(source);
        var external = ExternalTexture();
        var externalBytes = (byte[])external.PngBytes.Clone();
        var calls = 0;
        var actual = Assert.IsType<ModelDocument>(GrnModelAppearanceBuilder.Build(source, "model", name =>
        {
            calls++;
            Assert.Equal("art.png", name);
            return external;
        }, sourceIdentity: SourceIdentity, cancellationToken: TestContext.Current.CancellationToken));
        var expected = Legacy(TexturedModel(embedded), resolveTexture: _ => ExternalTexture());
        AssertAppearance(expected, actual);
        Assert.Equal(embedded ? 0 : 1, calls);
        Assert.Equal(SceneAlphaMode.Blend, Assert.Single(actual.Materials).AlphaMode);
        AssertPayloads(original, source);
        Assert.Equal(externalBytes, external.PngBytes);
        ClearPayloads(source);
        external.PngBytes.AsSpan().Clear();
        AssertAppearance(expected, actual);
        using var pixels = SixLabors.ImageSharp.Image.Load<Rgba32>(Assert.Single(actual.Images).CopyContent());
        Assert.Equal(embedded ? new Rgba32(255, 0, 0, 255) : new Rgba32(0, 0, 255, 255), pixels[0, 0]);
        Assert.Equal(new Rgba32(0, 255, 0, 127), pixels[1, 0]);
    }

    /// <summary>Cancellation is observed before decoding and after a synchronous texture callback returns, without modifying inputs.</summary>
    /// <param name="duringResolver">Whether the callback cancels the active build instead of canceling before entry.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellationDoesNotPublishOrMutatePreparedInput(bool duringResolver)
    {
        var source = TexturedModel(embedded: false);
        var original = Payloads(source);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (!duringResolver) cancellation.Cancel();
        var calls = 0;
        Assert.ThrowsAny<OperationCanceledException>(() => GrnModelAppearanceBuilder.Build(source, "canceled", _ =>
        {
            calls++;
            cancellation.Cancel();
            return ExternalTexture();
        }, cancellationToken: cancellation.Token));
        Assert.Equal(duringResolver ? 1 : 0, calls);
        Assert.ThrowsAny<OperationCanceledException>(() => GrnModelAppearanceBuilder.Build(source, source, "canceled",
            cancellationToken: cancellation.Token));
        AssertPayloads(original, source);
        Assert.NotNull(Build(source));
    }

    /// <summary>Compares the actual hierarchy, complete skin, channel values and ordinary material/image content.</summary>
    private static void AssertAppearance(ModelDocument expected, ModelDocument actual)
    {
        SceneValidation.Validate(actual, TestContext.Current.CancellationToken);
        Assert.Equal(expected.Nodes.Count, actual.Nodes.Count);
        for (var index = 0; index < expected.Nodes.Count; index++)
        {
            var left = expected.Nodes[index]; var right = actual.Nodes[index];
            Assert.Equal(left.LocalTransform, right.LocalTransform);
            Assert.Equal(left.Children, right.Children);
            Assert.Equal(left.MeshIndex, right.MeshIndex);
            Assert.Equal(left.SkinIndex, right.SkinIndex);
        }
        Assert.Equal(expected.Scenes[0].RootNodeIndices, actual.Scenes[0].RootNodeIndices);
        Assert.Equal(expected.Meshes.Count, actual.Meshes.Count);
        for (var mesh = 0; mesh < expected.Meshes.Count; mesh++)
        {
            Assert.Equal(expected.Meshes[mesh].Primitives.Count, actual.Meshes[mesh].Primitives.Count);
            for (var index = 0; index < expected.Meshes[mesh].Primitives.Count; index++)
            {
                var left = expected.Meshes[mesh].Primitives[index]; var right = actual.Meshes[mesh].Primitives[index];
                Assert.Equal(left.Vertices, right.Vertices);
                Assert.Equal(left.Indices, right.Indices);
                Assert.Equal(left.MaterialIndex, right.MaterialIndex);
                Assert.Equal(left.SkinInfluences!.InfluencesPerVertex, right.SkinInfluences!.InfluencesPerVertex);
                Assert.Equal(left.SkinInfluences.JointIndices, right.SkinInfluences.JointIndices);
                Assert.Equal(left.SkinInfluences.Weights, right.SkinInfluences.Weights);
            }
        }
        Assert.Equal(expected.Skins.Count, actual.Skins.Count);
        for (var index = 0; index < expected.Skins.Count; index++)
        {
            var left = expected.Skins[index]; var right = actual.Skins[index];
            Assert.Equal(left.JointNodeIndices, right.JointNodeIndices);
            Assert.Equal(left.InverseBindMatrices, right.InverseBindMatrices);
            Assert.Equal(left.SkeletonRootNodeIndex, right.SkeletonRootNodeIndex);
        }
        Assert.Equal(expected.Animations.Count, actual.Animations.Count);
        for (var index = 0; index < expected.Animations.Count; index++)
        {
            var left = expected.Animations[index]; var right = actual.Animations[index];
            Assert.Equal(left.DurationSeconds, right.DurationSeconds);
            Assert.Equal(left.TransformTracks.Count, right.TransformTracks.Count);
            for (var channel = 0; channel < left.TransformTracks.Count; channel++)
            {
                var before = left.TransformTracks[channel]; var after = right.TransformTracks[channel];
                Assert.Equal(before.NodeIndex, after.NodeIndex); Assert.Equal(before.Property, after.Property);
                Assert.Equal(before.Interpolation, after.Interpolation); Assert.Equal(before.Times, after.Times);
                Assert.Equal(before.Values, after.Values);
            }
            Assert.Equal(left.MatrixTracks.Count, right.MatrixTracks.Count);
            for (var channel = 0; channel < left.MatrixTracks.Count; channel++)
            {
                var before = left.MatrixTracks[channel]; var after = right.MatrixTracks[channel];
                Assert.Equal(before.NodeIndex, after.NodeIndex); Assert.Equal(before.Interpolation, after.Interpolation);
                Assert.Equal(before.Times, after.Times); Assert.Equal(before.Matrices, after.Matrices);
            }
        }
        Assert.Equal(expected.Materials.Count, actual.Materials.Count);
        for (var index = 0; index < expected.Materials.Count; index++)
        {
            var left = expected.Materials[index]; var right = actual.Materials[index];
            Assert.Equal(left.BaseColor, right.BaseColor); Assert.Equal(left.AlphaMode, right.AlphaMode);
            Assert.Equal(left.AlphaCutoff, right.AlphaCutoff); Assert.Equal(left.DoubleSided, right.DoubleSided);
            Assert.Equal(left.Unlit, right.Unlit); Assert.Equal(left.Texture, right.Texture);
        }
        Assert.Equal(expected.Samplers, actual.Samplers);
        Assert.Equal(expected.Images.Count, actual.Images.Count);
        for (var index = 0; index < expected.Images.Count; index++)
            Assert.Equal(expected.Images[index].CopyContent(), actual.Images[index].CopyContent());
    }

    /// <summary>Samples one independent workspace so comparisons also exercise complete deformation and coordinate parents.</summary>
    private static Vector3[] Positions(ModelDocument scene, float? time)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        if (time is { } value) evaluator.EvaluateClip(pose, 0, value, token);
        else evaluator.EvaluateRest(pose, token);
        Assert.Single(pose.Instances);
        return pose.GetWorldPositions(0).ToArray();
    }

    /// <summary>Checks sampled world positions with a tolerance for affine floating-point composition.</summary>
    private static void AssertPose(ModelDocument expected, ModelDocument actual, float? time)
    {
        var before = Positions(expected, time); var after = Positions(actual, time);
        Assert.Equal(before.Length, after.Length);
        for (var index = 0; index < before.Length; index++)
            Assert.InRange(Vector3.Distance(before[index], after[index]), 0, .0001f);
    }

    /// <summary>Seeks both persistent workspaces forward and back, checking that returning to zero restores the same vertices.</summary>
    private static void AssertPoseReplay(ModelDocument expected, ModelDocument actual)
    {
        var token = TestContext.Current.CancellationToken;
        var expectedEvaluator = new ScenePoseEvaluator(expected, token);
        var actualEvaluator = new ScenePoseEvaluator(actual, token);
        var before = expectedEvaluator.CreateWorkspace(expected.DefaultSceneIndex, token);
        var after = actualEvaluator.CreateWorkspace(actual.DefaultSceneIndex, token);
        Vector3[]? first = null;
        foreach (var time in SampleTimes)
        {
            expectedEvaluator.EvaluateClip(before, 0, time, token);
            actualEvaluator.EvaluateClip(after, 0, time, token);
            var expectedPositions = before.GetWorldPositions(0).ToArray();
            var actualPositions = after.GetWorldPositions(0).ToArray();
            Assert.Equal(expectedPositions.Length, actualPositions.Length);
            for (var vertex = 0; vertex < actualPositions.Length; vertex++)
                Assert.InRange(Vector3.Distance(expectedPositions[vertex], actualPositions[vertex]), 0, .0001f);
            if (time == 0 && first is not null) Assert.Equal(first, actualPositions);
            first ??= actualPositions;
        }
    }

    /// <summary>Builds an independent expected document through the existing legacy parser and native adapter.</summary>
    private static ModelDocument Legacy(GrannyFile source, bool animate = false, Func<string, ModelTexture?>? resolveTexture = null) =>
        Native(Assert.IsType<LegacyModelDocument>(GrnModelBuilder.Build(source, "model", resolveTexture, animate, SourceIdentity)));

    /// <summary>Requires the legacy comparison to be natively supported without exporter preprocessing.</summary>
    private static ModelDocument Native(LegacyModelDocument source)
    {
        Assert.True(NativeModelPreviewAdmission.TryAdapt(source, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        return scene!;
    }

    /// <summary>Uses the direct production builder with a stable source identity and test cancellation.</summary>
    private static ModelDocument Build(GrannyFile source, bool animate = false) =>
        Assert.IsType<ModelDocument>(GrnModelAppearanceBuilder.Build(source, "model", animate: animate,
            sourceIdentity: SourceIdentity, cancellationToken: TestContext.Current.CancellationToken));

    /// <summary>Expands the existing triangle's palette to six mapped source bones and encodes every positive weight.</summary>
    private static GrannyFile FullInfluenceModel()
    {
        var source = GrnModelBuilderTests.BoneModel(Enumerable.Range(0, 6)
            .Select(_ => GrnModelBuilderTests.BonePayload(0)).ToArray());
        var skin = new byte[12 + Triangle.Length * (4 + Palette.Length * 8)];
        BinaryPrimitives.WriteUInt32LittleEndian(skin, 3);
        BinaryPrimitives.WriteUInt32LittleEndian(skin.AsSpan(4), 5);
        BinaryPrimitives.WriteUInt32LittleEndian(skin.AsSpan(8), 6);
        var offset = 12;
        for (var vertex = 0; vertex < Triangle.Length; vertex++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(skin.AsSpan(offset), 6); offset += 4;
            for (var slot = 0; slot < Palette.Length; slot++, offset += 8)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(skin.AsSpan(offset), (uint)slot);
                BinaryPrimitives.WriteSingleLittleEndian(skin.AsSpan(offset + 4), slot + 1);
            }
        }
        var records = new List<GrannyRecord>();
        foreach (var record in source.Body!.Records)
        {
            if (record.Code == 0x0c0a) continue;
            if (record.Code == 0x0702) records.Add(Record(0x0702, skin));
            else if (record.Code == 0x0c03)
            {
                records.Add(Record(0x0c03, Words(1), Palette.Length));
                records.AddRange(Palette.Select(bone => Record(0x0c0a, Words((uint)bone))));
            }
            else records.Add(record);
        }
        return File(records);
    }

    /// <summary>Changes only the actual row-major scale/shear element of a reusable source bone fixture.</summary>
    private static byte[] BoneWithShear(uint parent, float shear)
    {
        var result = GrnModelBuilderTests.BonePayload(parent);
        BinaryPrimitives.WriteSingleLittleEndian(result.AsSpan(44), shear);
        return result;
    }

    /// <summary>Adds a one-bone explicit identity table with an independently chosen file-local root object ID.</summary>
    private static GrannyFile WithIdentity(GrannyFile source, uint objectId, string name = "model.grn")
    {
        var names = Enumerable.Range(1, (int)objectId).Select(index => index == objectId ? "root" : "unused").ToArray();
        var text = Encoding.ASCII.GetBytes("__ObjectName\0" + string.Join('\0', names) + "\0");
        var records = source.Body!.Records.ToList();
        records.AddRange([Record(0x0200, Words(objectId + 1, (uint)text.Length).Concat(text).ToArray()),
            Record(0x0507, descendants: 1), Record(0x0505), Record(0x0c08, Words(1)), Record(0x0c02, Words(objectId)),
            Record(0x0b01, descendants: checked((int)objectId * 2))]);
        for (uint index = 1; index <= objectId; index++)
            records.AddRange([Record(0x0b00, descendants: 1), Record(0x0f04, Words(index))]);
        records.Add(Record(0x0f03, descendants: checked((int)objectId * 3)));
        for (uint index = 1; index <= objectId; index++)
            records.AddRange([Record(0x0f00, descendants: 2), Record(0x0f01, Words(0), 1), Record(0x0f02, Words(0, index))]);
        return File(records, name);
    }

    /// <summary>Adds a named texture slot with optional authoritative RGBA bytes to the existing skinned triangle.</summary>
    /// <param name="embedded">Whether the texture slot includes its original pixel record.</param>
    /// <returns>The same real-layout source used by appearance and no-pixel inspection checks.</returns>
    internal static GrannyFile TexturedModel(bool embedded)
    {
        var source = GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]);
        var records = source.Body!.Records.Select(record => record.Code == 0x0d02
            ? Record(0x0d03, Words(0, 1, 1)) : record).ToList();
        var text = Encoding.ASCII.GetBytes("__FileName\0art.png\0");
        records.AddRange([Record(0x0200, Words(2, (uint)text.Length).Concat(text).ToArray()),
            Record(0x0f03, descendants: 3), Record(0x0f00, descendants: 2),
            Record(0x0f01, Words(0), 1), Record(0x0f02, Words(0, 1)),
            Record(0x0304, descendants: embedded ? 3 : 2), Record(0x0301, descendants: embedded ? 2 : 1),
            Record(0x0f04, Words(1))]);
        if (embedded) records.Add(TextureRecord([255, 0, 0, 255, 0, 255, 0, 127]));
        return File(records);
    }

    /// <summary>Provides visibly distinct fallback art through the existing raw decoder, with owned PNG bytes.</summary>
    private static ModelTexture ExternalTexture() => Assert.IsType<ModelTexture>(
        GrnModelBuilder.DecodeRawTexture(TextureRecord([0, 0, 255, 255, 0, 255, 0, 127]), "art"));

    /// <summary>Encodes the existing two-pixel uncompressed RGBA source layout.</summary>
    private static GrannyRecord TextureRecord(byte[] rgba) => Record(0x0303, Words(2, 1, 0).Concat(rgba).ToArray());

    /// <summary>Copies all record payloads so expected parsing cannot observe actual fixture mutation.</summary>
    private static GrannyFile Copy(GrannyFile source) => File(source.Body!.Records.Select(record =>
        Record((uint)record.Code, record.Payload.ToArray(), record.DescendantCount)), source.Name);

    /// <summary>Builds a semantic source whose encoded records are consumed by the production Granny readers.</summary>
    private static GrannyFile File(IEnumerable<GrannyRecord> records, string name = "model.grn") => new()
    {
        Name = name,
        Sections = [new GrannySection { Tag = GrannyFile.BodySectionTag, Records = records.ToArray() }]
    };

    /// <summary>Creates one owned source record with its original subtree extent.</summary>
    private static GrannyRecord Record(uint code, byte[]? payload = null, int descendants = 0) =>
        new() { Tag = 0xca5e0000 | code, Payload = payload ?? [], DescendantCount = descendants };

    /// <summary>Encodes little-endian source words independently of production table parsing.</summary>
    private static byte[] Words(params uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (var index = 0; index < words.Length; index++)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(index * 4), words[index]);
        return bytes;
    }

    /// <summary>Snapshots source payloads before preparation for mutation checks.</summary>
    private static byte[][] Payloads(GrannyFile source) => source.Body!.Records.Select(record => record.Payload.ToArray()).ToArray();

    /// <summary>Checks that preparation left every caller-owned encoded record unchanged.</summary>
    private static void AssertPayloads(byte[][] expected, GrannyFile actual)
    {
        Assert.Equal(expected.Length, actual.Body!.Records.Count);
        for (var index = 0; index < expected.Length; index++) Assert.Equal(expected[index], actual.Body.Records[index].Payload.ToArray());
    }

    /// <summary>Destroys only synthetic caller-owned buffers to detect deferred reads or borrowed result storage.</summary>
    private static void ClearPayloads(GrannyFile source)
    {
        foreach (var record in source.Body!.Records)
        {
            Assert.True(MemoryMarshal.TryGetArray(record.Payload, out var bytes));
            bytes.AsSpan().Clear();
        }
    }
}
