// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks direct Granny 2 preparation against legacy native geometry, exact bindings and sampled animation.</summary>
public sealed class Gr2ModelAppearanceBuilderTests
{
    private const string SourceIdentity = "fixture:models/body.gr2/occurrence:3";
    private const string AnimationIdentity = "fixture:animations/idle.gr2/occurrence:7";
    private static readonly float[] ReplayTimes = [0, .125f, .5f, 1.5f, 2, 0];

    /// <summary>Independent rigs and repeated names retain placement and bind shear after caller buffers retire and file export reopens.</summary>
    /// <param name="skinned">Whether triangles deform through a skin or an inverse-bind rigid attachment.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MultipleRigPlacementsSurvivePreparationAndExport(bool skinned)
    {
        var source = MultipleModels(skinned);
        var original = Payloads(source);
        var expected = Legacy(MultipleModels(skinned));
        var prepared = Assert.IsType<ModelPreviewPreparation>(Gr2ModelAppearanceBuilder.Prepare(source, "model",
            sourceIdentity: SourceIdentity, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(prepared.Document);
        Assert.Null(prepared.NativeUnsupportedReason);
        var actual = Assert.IsType<ModelDocument>(prepared.SharedScene);
        AssertAppearance(expected, actual);
        var retainedSource = actual.NativeStates.Select(state => state.CopyRawContent()).ToArray();
        Assert.NotEmpty(retainedSource);
        Assert.Equal(2, actual.Meshes.Count);
        Assert.Equal(2, actual.Skins.Count);
        Assert.Empty(actual.Skins[0].JointNodeIndices.Intersect(actual.Skins[1].JointNodeIndices));
        var points = Positions(actual);
        Assert.Equal(2, points.Length);
        for (var vertex = 0; vertex < 3; vertex++)
            Assert.InRange(Vector3.Distance(points[0][vertex] + new Vector3(5, 0, 0), points[1][vertex]), 0, .0001f);
        AssertPayloads(original, source);
        ClearPayloads(source);
        var exported = prepared.GetExportGlb(TestContext.Current.CancellationToken);
        Assert.Equal(2, exported.Triangles);
        var reopened = ModelPreviewPreparation.FromGlb(Assert.IsType<byte[]>(exported.Glb), "model", SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(reopened.NativeUnsupportedReason);
        AssertPositions(Positions(expected), Positions(Assert.IsType<ModelDocument>(reopened.SharedScene)));
        Assert.NotNull(prepared.GetGlb(TestContext.Current.CancellationToken).Glb);
        Assert.Same(exported.Glb, prepared.GetExportGlb(TestContext.Current.CancellationToken).Glb);
        AssertAppearance(expected, actual);
        for (var index = 0; index < retainedSource.Length; index++)
            Assert.Equal(retainedSource[index], actual.NativeStates[index].CopyRawContent());
    }

    /// <summary>Native skinning retains every ordered byte lane while the independent legacy projection still merges and normalizes.</summary>
    [Fact]
    public void FourStoredWeightLanesRetainPaletteAndDuplicateJointBehavior()
    {
        var source = FourLaneModel();
        var parts = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(FourLaneModel(), "model",
            cancellationToken: TestContext.Current.CancellationToken));
        var legacy = parts.ToLegacyDocument(TestContext.Current.CancellationToken);
        var legacyBindings = Assert.IsAssignableFrom<IReadOnlyList<ModelVertexSkin>>(
            Assert.Single(Assert.Single(legacy.Meshes).Primitives).VertexSkin);
        var expected = Native(legacy);
        var actual = Build(source);
        SceneValidation.ValidatePose(actual, TestContext.Current.CancellationToken);
        var before = Assert.Single(Assert.Single(expected.Meshes).Primitives);
        var after = Assert.Single(Assert.Single(actual.Meshes).Primitives);
        Assert.Equal(before.Vertices, after.Vertices);
        Assert.Equal(before.Indices, after.Indices);
        Assert.Equal(before.MaterialIndex, after.MaterialIndex);
        var influences = Assert.IsType<SceneSkinInfluences>(after.SkinInfluences);
        Assert.Equal(4, influences.InfluencesPerVertex);
        var rawWeights = Assert.IsAssignableFrom<IReadOnlyList<byte>>(influences.Granny2FourWeightBytes);
        ReadOnlySpan<int> expectedJoints = [1, 0, 1, 0];
        ReadOnlySpan<byte> expectedWeights = [64, 32, 16, 8];
        ReadOnlySpan<int> expectedBits = [0x3e808081, 0x3e008081, 0x3d808081, 0x3d008081];
        for (var vertex = 0; vertex < 3; vertex++)
        {
            var offset = vertex * influences.InfluencesPerVertex;
            for (var slot = 0; slot < 4; slot++)
            {
                Assert.Equal(expectedJoints[slot], influences.JointIndices[offset + slot]);
                Assert.Equal(expectedWeights[slot], rawWeights[offset + slot]);
                Assert.Equal(expectedBits[slot], BitConverter.SingleToInt32Bits(influences.Weights[offset + slot]));
            }
            Assert.Equal(new Vector4(1, 0, 0, 0), legacyBindings[vertex].Joints);
            Assert.Equal(2f / 3, legacyBindings[vertex].Weights.X, 6);
            Assert.Equal(1f / 3, legacyBindings[vertex].Weights.Y, 6);
            Assert.Equal(0f, legacyBindings[vertex].Weights.Z);
            Assert.Equal(0f, legacyBindings[vertex].Weights.W);
        }
        var retainedPositions = Positions(actual);
        ClearPayloads(source);
        AssertPositions(retainedPositions, Positions(actual));
    }

    /// <summary>Sparse root transforms and quadratic shear retain native curves, explicit clip identity and backward seeking.</summary>
    /// <param name="quadratic">Whether to bind a degree-two matrix curve instead of the sparse root-motion fixture.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeAnimationPreservesExactTransformsAndSeekReplay(bool quadratic)
    {
        var source = Gr2BindShearFixture.Create(true, Matrix4x4.Identity, shearedPlacement: true);
        var original = Payloads(source);
        var clips = Clips(quadratic).ToList();
        var expected = Native(Assert.IsType<LegacyModelDocument>(Gr2ModelBuilder.Build(
            Gr2BindShearFixture.Create(true, Matrix4x4.Identity, shearedPlacement: true), Clips(quadratic), "model")));
        var animationTree = quadratic ? null : Gr2TypeTree.Parse(Gr2Container.Parse(Gr2RootPlacementFixture.Create(), "idle.gr2"));
        var animationBytes = animationTree is null ? null : Payloads(animationTree);
        var prepared = Assert.IsType<ModelPreviewPreparation>(quadratic
            ? Gr2ModelAppearanceBuilder.Prepare(source, "model", animations: clips, sourceIdentity: SourceIdentity,
                animationSourceIdentity: AnimationIdentity, cancellationToken: TestContext.Current.CancellationToken)
            : Gr2ModelAppearanceBuilder.Prepare(source, animationTree, "model", null, SourceIdentity,
                AnimationIdentity, TestContext.Current.CancellationToken));
        Assert.Null(prepared.Document);
        var actual = Assert.IsType<ModelDocument>(prepared.SharedScene);
        AssertAppearance(expected, actual);
        Assert.Equal(SourceIdentity, actual.SourceIdentity);
        Assert.Equal(AnimationIdentity, JsonNode.Parse(actual.ExtrasJson!)!["aweAnimationSource"]!.GetValue<string>());
        var clip = Assert.Single(actual.Animations);
        Assert.Equal(quadratic ? "quadratic shear" : "root-placement", clip.Name);
        if (quadratic)
        {
            var track = Assert.Single(clip.MatrixTracks);
            Assert.Equal(new[] { -.5f, .5f, .5f, 2 }, track.Times);
            Assert.Equal(3f, track.CurveDurationSeconds);
            Assert.Contains(track.Matrices, matrix => matrix.M12 != 0 && matrix.M21 != 0);
        }
        AssertPayloads(original, source);
        if (animationTree is not null)
        {
            Assert.Contains(actual.NativeStates, state => JsonNode.Parse(state.PayloadJson)!["sourceIdentity"]?.GetValue<string>() == AnimationIdentity);
            AssertPayloads(animationBytes!, animationTree);
            ClearPayloads(animationTree);
        }
        ClearPayloads(source);
        clips.Clear();
        AssertReplay(expected, actual);
        var exported = prepared.GetExportGlb(TestContext.Current.CancellationToken);
        var reopened = ModelPreviewPreparation.FromGlb(Assert.IsType<byte[]>(exported.Glb), "model", SourceIdentity,
            TestContext.Current.CancellationToken);
        AssertReplay(expected, Assert.IsType<ModelDocument>(reopened.SharedScene));
    }

    /// <summary>External art wins, then proprietary decoding, then supported embedded decoding; unavailable encodings remain unresolved.</summary>
    /// <param name="encoding">The embedded Granny texture encoding.</param>
    /// <param name="subFormat">The embedded subtype; flag 0x8 remains unsupported for encoding 3.</param>
    /// <param name="external">Whether the source owner supplies matching external art.</param>
    /// <param name="proprietary">Whether an application codec supplies unsupported embedded pixels.</param>
    [Theory]
    [InlineData(1, 2, true, true)]
    [InlineData(3, 8, false, true)]
    [InlineData(1, 2, false, false)]
    [InlineData(3, 8, false, false)]
    public void TexturePrecedencePixelsAndUnsupportedDiagnosticsRemainOwned(int encoding, int subFormat, bool external, bool proprietary)
    {
        var source = TexturedModel(encoding, subFormat: subFormat);
        var original = Payloads(source);
        var externalArt = Texture(0, 0, 255);
        var proprietaryArt = Texture(0, 255, 0);
        var externalCalls = 0;
        var proprietaryCalls = 0;
        var prepared = Assert.IsType<ModelPreviewPreparation>(Gr2ModelAppearanceBuilder.Prepare(source, "model", name =>
        {
            externalCalls++;
            Assert.Equal("authored.tga", name);
            return external ? externalArt : null;
        }, (texture, _) =>
        {
            proprietaryCalls++;
            Assert.Equal(encoding, texture["Encoding"].ReadInt32());
            Assert.Equal(subFormat, texture["SubFormat"].ReadInt32());
            return proprietary ? proprietaryArt : null;
        }, sourceIdentity: SourceIdentity, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(prepared.Document);
        var actual = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var expected = Native(Assert.IsType<LegacyModelDocument>(Gr2ModelBuilder.Build(TexturedModel(encoding, subFormat: subFormat), "model",
            resolveTexture: _ => external ? Texture(0, 0, 255) : null,
            decodeProprietaryTexture: (_, _) => proprietary ? Texture(0, 255, 0) : null,
            sourceIdentity: SourceIdentity, cancellationToken: TestContext.Current.CancellationToken)));
        AssertAppearance(expected, actual, unresolvedMaterial: encoding == 3 && !external && !proprietary);
        Assert.Equal(1, externalCalls);
        Assert.Equal(external ? 0 : 1, proprietaryCalls);
        AssertPayloads(original, source);
        ClearPayloads(source);
        externalArt.PngBytes.AsSpan().Clear();
        proprietaryArt.PngBytes.AsSpan().Clear();
        var sourceDiagnostics = actual.Diagnostics.Where(diagnostic => diagnostic.Code != "awt.gr2.derived-appearance").ToArray();
        if (encoding == 3 && !external && !proprietary)
        {
            Assert.Empty(actual.Images);
            Assert.Equal("granny.texture.unsupported-encoding", Assert.Single(sourceDiagnostics).Code);
            Assert.Null(Assert.Single(actual.Materials).Texture);
            var requirement = Assert.Single(actual.Materials).Source!.RequiredPreparation!;
            Assert.Equal("awt.gr2.material-preparation", requirement.Code);
            Assert.Contains("encoding 3, subformat 8", requirement.Reason, StringComparison.Ordinal);
            Assert.Throws<NotSupportedException>(() => SceneValidation.RequirePreparedMaterials(actual,
                TestContext.Current.CancellationToken));
            Assert.Throws<NotSupportedException>(() => prepared.GetExportGlb(TestContext.Current.CancellationToken));
        }
        else
        {
            Assert.Empty(sourceDiagnostics);
            Assert.Null(Assert.Single(actual.Materials).Source?.RequiredPreparation);
            Assert.Equal(SceneAlphaMode.Blend, Assert.Single(actual.Materials).AlphaMode);
            using var pixels = SixLabors.ImageSharp.Image.Load<Rgba32>(Assert.Single(actual.Images).CopyContent());
            var color = external ? new Rgba32(0, 0, 255, 127) : new Rgba32(255, 0, 0, 127);
            if (!external && proprietary) color = new Rgba32(0, 255, 0, 127);
            Assert.Equal(color, pixels[0, 0]);
            var exported = prepared.GetExportGlb(TestContext.Current.CancellationToken);
            var reopened = ModelPreviewPreparation.FromGlb(Assert.IsType<byte[]>(exported.Glb), "model", SourceIdentity,
                TestContext.Current.CancellationToken);
            using var saved = SixLabors.ImageSharp.Image.Load<Rgba32>(
                Assert.Single(Assert.IsType<ModelDocument>(reopened.SharedScene).Images).CopyContent());
            Assert.Equal(color, saved[0, 0]);
        }
        Assert.NotNull(prepared.GetGlb(TestContext.Current.CancellationToken).Glb);
        Assert.Equal(1, externalCalls);
        Assert.Equal(external ? 0 : 1, proprietaryCalls);
        AssertAppearance(expected, actual, unresolvedMaterial: encoding == 3 && !external && !proprietary);
    }

    /// <summary>Cancellation prevents publication both before reading and after an application texture callback.</summary>
    [Fact]
    public void CancellationDoesNotPublishPreparedContent()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var source = TexturedModel(1);
        Assert.Throws<OperationCanceledException>(() => Gr2ModelAppearanceBuilder.Build(source, "model", cancellationToken: canceled.Token));
        Assert.Throws<OperationCanceledException>(() => Gr2ModelAppearanceBuilder.Prepare(source, "model", cancellationToken: canceled.Token));
        using var duringDecode = new CancellationTokenSource();
        var original = Payloads(source);
        Assert.Throws<OperationCanceledException>(() => Gr2ModelAppearanceBuilder.Prepare(source, "model", _ =>
        {
            duringDecode.Cancel();
            return Texture(0, 0, 255);
        }, cancellationToken: duringDecode.Token));
        AssertPayloads(original, source);
    }

    /// <summary>Unusable original inverse binds retain the explicit legacy preparation rather than claiming native fidelity.</summary>
    [Fact]
    public void SingularOriginalBindRetainsCompatibilityPreparation()
    {
        var source = Gr2BindShearFixture.Create(true, Matrix4x4.Identity, singularBind: true);
        var prepared = Assert.IsType<ModelPreviewPreparation>(Gr2ModelAppearanceBuilder.Prepare(source, "model",
            sourceIdentity: SourceIdentity, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(prepared.SharedScene);
        var legacy = Assert.IsType<LegacyModelDocument>(prepared.Document);
        Assert.Contains("no usable affine inverse", Assert.Single(legacy.NativePreviewLimitations), StringComparison.Ordinal);
        ClearPayloads(source);
        Assert.NotNull(prepared.GetGlb(TestContext.Current.CancellationToken).Glb);
    }

    /// <summary>Checks geometry, original node graph, binds, material state and pixels independently of metadata enrichment.</summary>
    private static void AssertAppearance(ModelDocument expected, ModelDocument actual, bool unresolvedMaterial = false)
    {
        if (unresolvedMaterial) SceneValidation.ValidateStructure(actual, TestContext.Current.CancellationToken);
        else SceneValidation.Validate(actual, TestContext.Current.CancellationToken);
        Assert.Equal("Granny2", actual.SourceFormat);
        Assert.Single(actual.Diagnostics, diagnostic => diagnostic.Code == "awt.gr2.derived-appearance");
        Assert.Equal(expected.Diagnostics.Select(diagnostic => diagnostic.Code),
            actual.Diagnostics.Where(diagnostic => diagnostic.Code != "awt.gr2.derived-appearance").Select(diagnostic => diagnostic.Code));
        Assert.Equal(expected.Nodes.Count, actual.Nodes.Count);
        for (var index = 0; index < expected.Nodes.Count; index++)
        {
            var before = expected.Nodes[index]; var after = actual.Nodes[index];
            Assert.Equal(before.LocalTransform, after.LocalTransform);
            Assert.Equal(before.Children, after.Children);
            Assert.Equal(before.MeshIndex, after.MeshIndex);
            Assert.Equal(before.SkinIndex, after.SkinIndex);
        }
        Assert.Equal(expected.Meshes.Count, actual.Meshes.Count);
        for (var index = 0; index < expected.Meshes.Count; index++)
        {
            var before = Assert.Single(expected.Meshes[index].Primitives);
            var after = Assert.Single(actual.Meshes[index].Primitives);
            Assert.Equal(before.Vertices, after.Vertices);
            Assert.Equal(before.Indices, after.Indices);
            Assert.Equal(before.MaterialIndex, after.MaterialIndex);
            Assert.Equal(before.SkinInfluences?.InfluencesPerVertex, after.SkinInfluences?.InfluencesPerVertex);
            Assert.Equal(before.SkinInfluences?.JointIndices, after.SkinInfluences?.JointIndices);
            Assert.Equal(before.SkinInfluences?.Weights, after.SkinInfluences?.Weights);
        }
        Assert.Equal(expected.Skins.Count, actual.Skins.Count);
        for (var index = 0; index < expected.Skins.Count; index++)
        {
            Assert.Equal(expected.Skins[index].JointNodeIndices, actual.Skins[index].JointNodeIndices);
            Assert.Equal(expected.Skins[index].InverseBindMatrices, actual.Skins[index].InverseBindMatrices);
        }
        Assert.Equal(expected.Animations.Count, actual.Animations.Count);
        for (var index = 0; index < expected.Animations.Count; index++)
        {
            var before = expected.Animations[index]; var after = actual.Animations[index];
            Assert.Equal(before.DurationSeconds, after.DurationSeconds);
            Assert.Equal(before.TransformTracks.Count, after.TransformTracks.Count);
            for (var channel = 0; channel < before.TransformTracks.Count; channel++)
            {
                var left = before.TransformTracks[channel]; var right = after.TransformTracks[channel];
                Assert.Equal(left.NodeIndex, right.NodeIndex); Assert.Equal(left.Property, right.Property);
                Assert.Equal(left.Interpolation, right.Interpolation); Assert.Equal(left.Times, right.Times);
                Assert.Equal(left.Values, right.Values);
            }
            Assert.Equal(before.MatrixTracks.Count, after.MatrixTracks.Count);
            for (var channel = 0; channel < before.MatrixTracks.Count; channel++)
            {
                var left = before.MatrixTracks[channel]; var right = after.MatrixTracks[channel];
                Assert.Equal(left.NodeIndex, right.NodeIndex); Assert.Equal(left.Interpolation, right.Interpolation);
                Assert.Equal(left.Times, right.Times); Assert.Equal(left.Matrices, right.Matrices);
                Assert.Equal(left.CurveDurationSeconds, right.CurveDurationSeconds);
            }
            Assert.Equal(before.TransformBases.Count, after.TransformBases.Count);
            for (var channel = 0; channel < before.TransformBases.Count; channel++)
            {
                Assert.Equal(before.TransformBases[channel].NodeIndex, after.TransformBases[channel].NodeIndex);
                Assert.Equal(before.TransformBases[channel].PostTransform, after.TransformBases[channel].PostTransform);
            }
        }
        Assert.Equal(expected.Materials.Count, actual.Materials.Count);
        for (var index = 0; index < expected.Materials.Count; index++)
        {
            var before = expected.Materials[index]; var after = actual.Materials[index];
            Assert.Equal(before.BaseColor, after.BaseColor);
            Assert.Equal(before.AlphaMode, after.AlphaMode);
            Assert.Equal(before.DoubleSided, after.DoubleSided);
            Assert.Equal(before.Unlit, after.Unlit);
            Assert.Equal(before.Texture, after.Texture);
        }
        Assert.Equal(expected.Samplers, actual.Samplers);
        Assert.Equal(expected.Images.Count, actual.Images.Count);
        for (var index = 0; index < expected.Images.Count; index++)
            Assert.Equal(expected.Images[index].CopyContent(), actual.Images[index].CopyContent());
    }

    /// <summary>Compares persistent workspaces after forward and backward native animation seeks.</summary>
    private static void AssertReplay(ModelDocument expected, ModelDocument actual)
    {
        var token = TestContext.Current.CancellationToken;
        var beforeEvaluator = new ScenePoseEvaluator(expected, token);
        var afterEvaluator = new ScenePoseEvaluator(actual, token);
        var before = beforeEvaluator.CreateWorkspace(expected.DefaultSceneIndex, token);
        var after = afterEvaluator.CreateWorkspace(actual.DefaultSceneIndex, token);
        Vector3[][]? first = null;
        foreach (var time in ReplayTimes)
        {
            beforeEvaluator.EvaluateClip(before, 0, time, token);
            afterEvaluator.EvaluateClip(after, 0, time, token);
            var points = Enumerable.Range(0, after.Instances.Count).Select(index => after.GetWorldPositions(index).ToArray()).ToArray();
            AssertPositions(Enumerable.Range(0, before.Instances.Count).Select(index => before.GetWorldPositions(index).ToArray()).ToArray(), points);
            if (time == 0 && first is not null) AssertPositions(first, points);
            first ??= points;
        }
    }

    /// <summary>Evaluates every instance with its exact rest transforms and inverse binds.</summary>
    private static Vector3[][] Positions(ModelDocument scene)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        return Enumerable.Range(0, pose.Instances.Count).Select(index => pose.GetWorldPositions(index).ToArray()).ToArray();
    }

    /// <summary>Checks actual world-space geometry with only floating-point composition tolerance.</summary>
    private static void AssertPositions(Vector3[][] expected, Vector3[][] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var instance = 0; instance < expected.Length; instance++)
        {
            Assert.Equal(expected[instance].Length, actual[instance].Length);
            for (var vertex = 0; vertex < expected[instance].Length; vertex++)
                Assert.InRange(Vector3.Distance(expected[instance][vertex], actual[instance][vertex]), 0, .0001f);
        }
    }

    /// <summary>Uses the existing reflected builder and native adapter as a separate normalized comparison.</summary>
    private static ModelDocument Legacy(Gr2TypeTree source) => Native(Assert.IsType<LegacyModelDocument>(
        Gr2ModelBuilder.Build(source, "model", sourceIdentity: SourceIdentity, cancellationToken: TestContext.Current.CancellationToken)));

    /// <summary>Requires exact native admission rather than the historical browser matrix approximation.</summary>
    private static ModelDocument Native(LegacyModelDocument source)
    {
        Assert.True(NativeModelPreviewAdmission.TryAdapt(source, out var scene, out var reason, TestContext.Current.CancellationToken), reason);
        return Assert.IsType<ModelDocument>(scene);
    }

    /// <summary>Builds the direct scene with its source owner's explicit identity.</summary>
    private static ModelDocument Build(Gr2TypeTree source) => Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(source, "model",
        sourceIdentity: SourceIdentity, cancellationToken: TestContext.Current.CancellationToken));

    /// <summary>Reuses encoded sparse-root curves or the independently authored quadratic fixture, with exact skeleton names.</summary>
    private static IReadOnlyList<Gr2AnimationClip> Clips(bool quadratic)
    {
        if (!quadratic)
            return Gr2AnimationReader.Read(Gr2TypeTree.Parse(Gr2Container.Parse(Gr2RootPlacementFixture.Create(), "idle.gr2")));
        var emptyPosition = Gr2AnimationCurveFixture.ReadCurve(0, [], [], 3);
        var emptyOrientation = Gr2AnimationCurveFixture.ReadCurve(0, [], [], 4);
        return [new Gr2AnimationClip("idle.gr2: clip[0]", "quadratic shear", 3, 1f / 30,
            [new Gr2AnimationTrackGroup("Bone_00", Matrix4x4.Identity,
                [new Gr2TransformTrack("Bone_28", emptyPosition, emptyOrientation, Gr2QuadraticMatrixFixture.Curve([-.5f, .5f, .5f, 2]))])])];
    }

    /// <summary>Combines existing model fixtures as independent logical sections, preserving duplicate authored rig and mesh names.</summary>
    internal static Gr2TypeTree MultipleModels(bool skinned)
    {
        var first = Gr2BindShearFixture.Create(skinned, Matrix4x4.Identity, shearedPlacement: true);
        var placement = Matrix4x4.CreateTranslation(5, 0, 0); placement.M12 = 2;
        var second = Gr2BindShearFixture.Create(skinned, Matrix4x4.Identity, modelPlacement: placement);
        var data = first.File.Sections[0].Data.ToArray();
        var relocations = first.File.Sections[0].Source.Relocations.ToList();
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(2048), 2);
        relocations.Add(new Gr2Relocation(2068, new Gr2Address(1, 2080)));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(2068), 0xbaadf00d);
        return Parse([Section(data, relocations, 0), CopySection(second, 1)]);
    }

    /// <summary>Changes only the existing triangle's palette and four-byte weight/index lanes; all source schemas remain original.</summary>
    private static Gr2TypeTree FourLaneModel()
    {
        var source = Gr2BindShearFixture.Create(true, Matrix4x4.Identity);
        var data = source.File.Sections[0].Data.ToArray();
        var relocations = source.File.Sections[0].Source.Relocations.ToList();
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(2244), 2);
        SetRelocation(relocations, 2248, new Gr2Address(0, 6200));
        relocations.Add(new Gr2Relocation(6200, source.File.Sections[0].Relocations[2624]));
        relocations.Add(new Gr2Relocation(6204, source.File.Sections[0].Relocations[2272]));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(6200), 0xbaadf00d);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(6204), 0xbaadf00d);
        for (var vertex = 0; vertex < 3; vertex++)
            new byte[] { 64, 32, 16, 8, 0, 1, 0, 1 }.CopyTo(data, 2720 + vertex * 40 + 32);
        return Parse([Section(data, relocations, 0)]);
    }

    /// <summary>Attaches the existing reflected mip fixture to the existing model material through a small independent reference schema.</summary>
    internal static Gr2TypeTree TexturedModel(int encoding, byte[]? pixels = null, int subFormat = 2)
    {
        var source = Gr2BindShearFixture.Create(true, Matrix4x4.Identity);
        var texture = Gr2MipTextureFixture.Create(encoding, 1, 1,
            [pixels ?? Gr2MipTextureFixture.Raw(1, 1, 255, 0, 0, 127)], subFormat: subFormat);
        var data = source.File.Sections[0].Data.ToArray();
        var relocations = source.File.Sections[0].Source.Relocations.ToList();
        data.AsSpan(1504, 32).CopyTo(data.AsSpan(6000));
        relocations.Add(new Gr2Relocation(6004, source.File.Sections[0].Relocations[1508]));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(6032), (int)Gr2MemberType.Reference);
        Encoding.ASCII.GetBytes("Texture\0", data.AsSpan(6100));
        relocations.Add(new Gr2Relocation(6036, new Gr2Address(0, 6100)));
        relocations.Add(new Gr2Relocation(6040, new Gr2Address(1, texture.Type.Address.Offset)));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(6036), 0xbaadf00d);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(6040), 0xbaadf00d);
        SetRelocation(relocations, 1448, new Gr2Address(0, 6000));
        SetRelocation(relocations, 2616, new Gr2Address(0, 6080));
        relocations.Add(new Gr2Relocation(6080, source.File.Sections[0].Relocations[2632]));
        relocations.Add(new Gr2Relocation(6084, new Gr2Address(1, texture.Address.Offset)));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(6080), 0xbaadf00d);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(6084), 0xbaadf00d);
        return Parse([Section(data, relocations, 0), CopySection(texture.Tree, 1)]);
    }

    /// <summary>Provides a distinguishable soft-alpha PNG through the existing application image encoder.</summary>
    private static ModelTexture Texture(byte red, byte green, byte blue) => new()
    {
        Name = "callback", Width = 1, Height = 1, HasTransparency = true, HasSoftAlpha = true,
        PngBytes = ImageWriter.WritePngToMemory(1, 1, [red, green, blue, 127])
    };

    /// <summary>Retargets an existing logical pointer without changing its encoded process-address placeholder.</summary>
    private static void SetRelocation(List<Gr2Relocation> relocations, int offset, Gr2Address target)
    {
        var index = relocations.FindIndex(relocation => relocation.SourceOffset == offset);
        Assert.InRange(index, 0, relocations.Count - 1);
        relocations[index] = new Gr2Relocation(offset, target);
    }

    /// <summary>Copies one existing single-section fixture into a different logical section, including its schema relocations.</summary>
    private static Gr2Section CopySection(Gr2TypeTree source, int index) => Section(source.File.Sections[0].Data.ToArray(),
        source.File.Sections[0].Source.Relocations.Select(relocation => new Gr2Relocation(relocation.SourceOffset,
            new Gr2Address(index, relocation.Target.Offset))).ToArray(), index);

    /// <summary>Wraps owned fixture bytes and logical relocations in the production expanded-section input.</summary>
    private static Gr2Section Section(byte[] data, IReadOnlyList<Gr2Relocation> relocations, int index) => new()
    {
        Index = index, Compression = Gr2Compression.None, DataOffset = 0, DataSize = data.Length, ExpandedDataSize = data.Length,
        Alignment = 4, First16Bit = data.Length, First8Bit = data.Length, RelocationsOffset = 0,
        Relocations = relocations, MarshallingOffset = 0, Marshalling = [], Data = data
    };

    /// <summary>Reuses the model fixture's original root addresses and production reflection parser for composed sections.</summary>
    private static Gr2TypeTree Parse(IReadOnlyList<Gr2Section> sections) => Gr2TypeTree.Parse(new Gr2Container
    {
        Name = "model.gr2", HeaderSize = 0, HeaderFormat = 0, Version = 6, TotalSize = sections.Sum(section => section.DataSize),
        Crc = 0, SectionArrayOffset = 0, RootTypeDefinition = new Gr2Address(0, 0), RootObject = new Gr2Address(0, 2048),
        TypeTag = 0x8000000b, ExtraTags = [0u, 0u, 0u, 0u], Sections = sections
    });

    /// <summary>Copies source section bytes before preparation to detect writes into borrowed source memory.</summary>
    private static byte[][] Payloads(Gr2TypeTree source) => source.File.Sections.Select(section => section.Data.ToArray()).ToArray();

    /// <summary>Requires every source section to remain byte-identical after preparation or cancellation.</summary>
    private static void AssertPayloads(byte[][] expected, Gr2TypeTree source)
    {
        Assert.Equal(expected.Length, source.File.Sections.Count);
        for (var index = 0; index < expected.Length; index++) Assert.Equal(expected[index], source.File.Sections[index].Data.ToArray());
    }

    /// <summary>Destroys only synthetic caller-owned sections, exposing deferred reads or retained mutable storage.</summary>
    private static void ClearPayloads(Gr2TypeTree source)
    {
        foreach (var section in source.File.Sections)
        {
            Assert.True(MemoryMarshal.TryGetArray(section.Data, out var bytes));
            bytes.AsSpan().Clear();
        }
    }
}
