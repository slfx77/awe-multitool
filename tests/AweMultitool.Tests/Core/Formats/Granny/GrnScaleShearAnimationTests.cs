using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Formats.Mesh;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Exercises raw Granny 1 scale/shear decoding through native deformation and the existing GLB sidecar.</summary>
public sealed class GrnScaleShearAnimationTests
{
    private static readonly ModelTrs[] Rest = [new(Vector3.Zero, Quaternion.Identity, Vector3.One)];
    private static readonly float[] Times = [0, 1];

    /// <summary>Signed scale and off-diagonal controls survive decoding, child targeting, playback and export.</summary>
    /// <param name="degree">The supported source curve degree.</param>
    /// <param name="expectedScale">Expected X scaling at the midpoint.</param>
    /// <param name="expectedShear">Expected X displacement of the Y-axis vertex.</param>
    [Theory]
    [InlineData(0u, -3f, 0.75f)]
    [InlineData(1u, -2f, 0.5f)]
    public void SourceMatricesReachNativeAndExportedMatrixChild(uint degree, float expectedScale, float expectedShear)
    {
        var first = Matrix(-1, 0.25f);
        var last = Matrix(-3, 0.75f);
        var source = Source(degree, first, last);
        var decoded = Assert.Single(GrnAnimation.Decode(source, "clip")!.Tracks);
        Assert.Equal(degree, decoded.ScaleShearDegree);
        Assert.Equal(Times, decoded.ScaleTimes);
        Assert.Equal(new[] { first, last }, decoded.ScaleShearMatrices);
        Assert.Equal(1, decoded.Scales[0].X); // Legacy inspection retains unsigned magnitudes.

        var document = Document();
        GrnModelBuilder.AttachSelfAnimation(document, Rest, source, "clip");
        Assert.Empty(document.NativePreviewLimitations);
        var track = Assert.Single(Assert.Single(document.SkeletalAnimations).MatrixTracks);
        Assert.Equal(1, track.NodeIndex);
        Assert.NotNull(document.Nodes[0].LocalTrs);
        Assert.Null(document.Nodes[track.NodeIndex].LocalTrs);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var evaluator = new ScenePoseEvaluator(scene, TestContext.Current.CancellationToken);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, TestContext.Current.CancellationToken);
        evaluator.EvaluateClip(pose, 0, 0.5f, TestContext.Current.CancellationToken);
        Assert.Equal(expectedScale, pose.GetWorldPositions(0).Span[1].X);
        Assert.Equal(expectedShear, pose.GetWorldPositions(0).Span[2].X);
        evaluator.EvaluateClip(pose, 0, 1, TestContext.Current.CancellationToken);
        Assert.Equal(-3, pose.GetWorldPositions(0).Span[1].X);

        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.NotNull(bytes);
        Assert.Equal(1, triangles);
        var jsonLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
        using var json = JsonDocument.Parse(bytes.AsMemory(20, jsonLength));
        var root = json.RootElement;
        var exported = root.GetProperty("extras").GetProperty("aweMatrixAnimations")
            .GetProperty("clips")[0].GetProperty("tracks")[0];
        Assert.Equal(degree == 0 ? "STEP_NEXT" : "LINEAR", exported.GetProperty("interpolation").GetString());
        var nodeIndex = exported.GetProperty("node").GetInt32();
        Assert.Equal("bone0_scaleShear", root.GetProperty("nodes")[nodeIndex].GetProperty("name").GetString());
        using var stream = new MemoryStream(bytes, writable: false);
        var model = ModelRoot.ReadGLB(stream);
        Assert.Equal(new[] { first, last }, model.LogicalAccessors[exported.GetProperty("output").GetInt32()]
            .AsMatrix4x4Array().ToArray());
    }

    /// <summary>A constant full matrix requires no speculative higher-degree interpolation.</summary>
    [Fact]
    public void ConstantHigherDegreeRetainsTheExactSignedMatrix()
    {
        var matrix = Matrix(-2, 0.125f);
        var document = Document();
        GrnModelBuilder.AttachSelfAnimation(document, Rest, Source(7, matrix, matrix), "constant");
        Assert.Empty(document.NativePreviewLimitations);
        var track = Assert.Single(Assert.Single(document.SkeletalAnimations).MatrixTracks);
        Assert.Equal(ModelKeyframeInterpolation.StepNext, track.Interpolation);
        Assert.Equal(new[] { matrix, matrix }, track.Matrices);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out _, out var reason,
            TestContext.Current.CancellationToken), reason);
    }

    /// <summary>A varying higher-degree curve remains an explicit unsupported source behavior.</summary>
    [Fact]
    public void VaryingHigherDegreeIsNotSilentlyFlattenedOrAdmitted()
    {
        var document = Document();
        GrnModelBuilder.AttachSelfAnimation(document, Rest, Source(3, Matrix(-1, 0), Matrix(-2, 1)), "unsupported");
        Assert.Empty(Assert.Single(document.SkeletalAnimations).MatrixTracks);
        Assert.Contains("degree-3", Assert.Single(document.NativePreviewLimitations));
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out _, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Contains("degree-3", reason);
    }

    /// <summary>Unsupported source matrices remain disclosed while the shared writer preserves the historical RT and skin output.</summary>
    [Fact]
    public void VaryingHigherDegreeExportsPreparedChannelsWithExactLimitations()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Source(3, Matrix(-1, 0), Matrix(-2, 1), withMotion: true);
        var document = Document();
        GrnModelBuilder.AttachSelfAnimation(document, Rest, source, "unsupported");
        const string limitation = "Granny 1 varying degree-3 scale/shear curve at node 1 is unsupported.";
        Assert.Equal(limitation, Assert.Single(document.NativePreviewLimitations));
        var clip = Assert.Single(document.SkeletalAnimations);
        Assert.Equal(1, clip.Duration);
        Assert.Empty(clip.MatrixTracks);
        var tracks = clip.Tracks.ToArray();
        Assert.Equal(2, tracks.Length);
        var times = tracks.Select(static track => track.Times.ToArray()).ToArray();
        var translations = Assert.Single(tracks, static track => track.Translations is not null).Translations!.ToArray();
        var rotations = Assert.Single(tracks, static track => track.Rotations is not null).Rotations!.ToArray();
        var nodes = document.Nodes.ToArray();
        var skin = Assert.Single(document.Skins);
        var jointNodes = skin.JointNodeIndices.ToArray();
        var inverseBinds = skin.InverseBindMatrices.ToArray();
        var primitive = Assert.Single(Assert.Single(document.Meshes).Primitives);
        var vertices = primitive.Vertices.ToArray();
        var bindings = primitive.VertexSkin!.ToArray();
        var payload = source.Body!.OfCode(0x1204).Single().Payload.ToArray();
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out _, out var nativeReason, token));
        Assert.Equal(limitation, nativeReason);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForExport(document, out _, out var exportReason, token));
        Assert.Equal(limitation, exportReason);

        var legacyDocument = Document(ModelSourceKind.Generic);
        GrnModelBuilder.AttachSelfAnimation(legacyDocument, Rest, source, "unsupported");
        Assert.Equal(limitation, Assert.Single(legacyDocument.NativePreviewLimitations));
        Assert.Equivalent(clip, Assert.Single(legacyDocument.SkeletalAnimations), strict: true);
        // The frozen prepared reference omitted the same matrix channel and retained
        // these exact RT channels, skin and geometry when degree two was unsupported.
        // Only its diagnostic degree changed; restore that reference text without
        // changing the actual degree-three export or the exact baseline fingerprint.
        legacyDocument.NativePreviewLimitations[0] =
            "Granny 1 varying degree-2 scale/shear curve at node 1 is unsupported.";
        var legacy = ModelRoot.ParseGLB(LegacyGltfBaseline.Read(legacyDocument, false));
        var expectedClip = Assert.Single(legacy.LogicalAnimations);
        Assert.Equal(.5f, expectedClip.Duration);
        var expectedNode = Assert.Single(legacy.LogicalNodes, static node => node.Name == "bone0");
        var expectedTranslations = expectedClip.FindTranslationChannel(expectedNode).GetTranslationSampler().GetLinearKeys().ToArray();
        var expectedRotations = expectedClip.FindRotationChannel(expectedNode).GetRotationSampler().GetLinearKeys().ToArray();

        var browser = GltfModelExporter.BuildGlbBytes(document);
        var saved = GltfModelExporter.Save(document, output.Root, "limited", token);
        Assert.Equal(1, browser.Triangles);
        Assert.Equal(1, saved.Triangles);
        foreach (var bytes in new[] { Assert.IsType<byte[]>(browser.GlbBytes), File.ReadAllBytes(Assert.IsType<string>(saved.OutputPath)) })
        {
            var graph = ModelRoot.ParseGLB(bytes);
            Assert.Equal("Granny1", graph.Extras!["multitoolSceneSource"]!["format"]!.GetValue<string>());
            var disclosure = graph.Extras["aweExportLimitations"]!;
            Assert.Equal(1, disclosure["version"]!.GetValue<int>());
            Assert.Equal("legacy-prepared-channels", disclosure["policy"]!.GetValue<string>());
            Assert.False(disclosure["nativeFidelity"]!.GetValue<bool>());
            Assert.Equal(limitation, Assert.Single(disclosure["limitations"]!.AsArray())!.GetValue<string>());
            Assert.Null(graph.Extras["aweMatrixAnimations"]);
            Assert.Null(graph.Extras["multitoolMatrixAnimations"]);
            Assert.Single(graph.LogicalSkins);
            var encoded = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
            Assert.NotNull(encoded.GetVertexAccessor("JOINTS_0"));
            Assert.NotNull(encoded.GetVertexAccessor("WEIGHTS_0"));
            var actualClip = Assert.Single(graph.LogicalAnimations);
            Assert.Equal(expectedClip.Name, actualClip.Name);
            Assert.Equal(expectedClip.Duration, actualClip.Duration);
            Assert.Equal(2, actualClip.Channels.Count);
            var target = Assert.Single(graph.LogicalNodes, static node => node.Name == "bone0");
            Assert.Equal(expectedTranslations, actualClip.FindTranslationChannel(target).GetTranslationSampler().GetLinearKeys().ToArray());
            Assert.Equal(expectedRotations, actualClip.FindRotationChannel(target).GetRotationSampler().GetLinearKeys().ToArray());
        }

        Assert.Null(document.ExtrasJson);
        Assert.Equal(limitation, Assert.Single(document.NativePreviewLimitations));
        Assert.Equal(nodes, document.Nodes);
        Assert.Same(skin, Assert.Single(document.Skins));
        Assert.Equal(jointNodes, skin.JointNodeIndices);
        Assert.Equal(inverseBinds, skin.InverseBindMatrices);
        Assert.Equal(vertices, primitive.Vertices);
        Assert.Equal(bindings, primitive.VertexSkin);
        Assert.Same(clip, Assert.Single(document.SkeletalAnimations));
        Assert.Equal(1, clip.Duration);
        Assert.Empty(clip.MatrixTracks);
        Assert.Equal(tracks, clip.Tracks);
        for (var index = 0; index < tracks.Length; index++) Assert.Equal(times[index], tracks[index].Times);
        Assert.Equal(translations, Assert.Single(tracks, static track => track.Translations is not null).Translations);
        Assert.Equal(rotations, Assert.Single(tracks, static track => track.Rotations is not null).Rotations);
        Assert.Equal(payload, source.Body!.OfCode(0x1204).Single().Payload.ToArray());
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out _, out nativeReason, token));
        Assert.Equal(limitation, nativeReason);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForExport(document, out _, out exportReason, token));
        Assert.Equal(limitation, exportReason);
    }

    /// <summary>Creates a signed affine scale/shear control in the source's row-vector convention.</summary>
    /// <param name="scale">The reflected X scale.</param>
    /// <param name="shear">The X displacement contributed by Y.</param>
    /// <returns>A complete affine matrix.</returns>
    private static Matrix4x4 Matrix(float scale, float shear)
    {
        var result = Matrix4x4.CreateScale(scale, 1, 1);
        result.M21 = shear;
        return result;
    }

    /// <summary>Encodes one actual-layout 1204 track with independent RT and full scale controls.</summary>
    /// <param name="degree">The scale degree header word.</param>
    /// <param name="first">The first raw scale/shear matrix.</param>
    /// <param name="last">The final raw scale/shear matrix.</param>
    /// <param name="withMotion">Whether RT channels include a second moving key at half the scale channel's duration.</param>
    /// <returns>A semantic file whose track payload is consumed by the production decoder.</returns>
    internal static GrannyFile Source(uint degree, Matrix4x4 first, Matrix4x4 last, bool withMotion = false)
    {
        var rtCount = withMotion ? 2u : 1u;
        var payload = new byte[checked((int)GrnAnimation.TrackPayloadLength(rtCount, rtCount, 2))];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(5 * 4), degree);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(6 * 4), rtCount);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(7 * 4), rtCount);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8 * 4), 2);
        var count = (int)rtCount;
        BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(52 + (2 * count + 1) * 4), 1);
        var positionOffset = 52 + (2 * count + 2) * 4;
        var rotationOffset = positionOffset + count * 12;
        BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(rotationOffset + 12), 1);
        if (withMotion)
        {
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(52 + 4), .5f);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(52 + (count + 1) * 4), .5f);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(positionOffset + 12), 2);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(rotationOffset + 16 + 8), MathF.Sqrt(.5f));
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(rotationOffset + 16 + 12), MathF.Sqrt(.5f));
        }
        var scaleOffset = rotationOffset + count * 16;
        WriteMatrix(payload.AsSpan(scaleOffset), first);
        WriteMatrix(payload.AsSpan(scaleOffset + 36), last);
        return new GrannyFile
        {
            Name = "scale.grn",
            Sections = [new GrannySection
            {
                Tag = GrannyFile.BodySectionTag,
                Records = [new GrannyRecord { Tag = 0xca5e1204, Payload = payload, DescendantCount = 0 }]
            }]
        };
    }

    /// <summary>Writes only the nine authored row-major scale/shear components.</summary>
    /// <param name="destination">At least 36 writable bytes.</param>
    /// <param name="matrix">The affine source matrix.</param>
    private static void WriteMatrix(Span<byte> destination, Matrix4x4 matrix)
    {
        ReadOnlySpan<float> values = [matrix.M11, matrix.M12, matrix.M13, matrix.M21, matrix.M22, matrix.M23,
            matrix.M31, matrix.M32, matrix.M33];
        for (var index = 0; index < values.Length; index++)
            BinaryPrimitives.WriteSingleLittleEndian(destination.Slice(index * 4, 4), values[index]);
    }

    /// <summary>Creates a TRS parent, raw child skin joint and a separately rooted skinned triangle.</summary>
    /// <param name="kind">The production producer identity, or Generic to identify the frozen independent oracle.</param>
    /// <returns>A complete unlit Granny model with identity bind transforms.</returns>
    private static LegacyModelDocument Document(ModelSourceKind kind = ModelSourceKind.Granny1)
    {
        var document = new LegacyModelDocument { Name = "scale", SourceKind = kind };
        document.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var parent = new ModelNode { Name = "bone0", LocalTrs = Rest[0] };
        parent.ChildNodeIndices.Add(1);
        document.Nodes.Add(parent);
        document.Nodes.Add(new ModelNode { Name = "bone0_scaleShear" });
        document.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, SkinIndex = 0 });
        document.Skins.Add(new ModelSkin
        {
            Name = "skin",
            JointNodeIndices = [1],
            InverseBindMatrices = [Matrix4x4.Identity],
            SkeletonRootNodeIndex = 0
        });
        var mesh = new ModelMesh { Name = "mesh" };
        var binding = new ModelVertexSkin(Vector4.Zero, new Vector4(1, 0, 0, 0));
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            VertexSkin = [binding, binding, binding],
            Vertices =
            [
                new ModelVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new ModelVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new ModelVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)
            ]
        });
        document.Meshes.Add(mesh);
        var scene = new ModelScene { Name = "scale" };
        scene.RootNodeIndices.AddRange([0, 2]);
        document.Scenes.Add(scene);
        return document;
    }
}
