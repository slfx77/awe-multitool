// SPDX-License-Identifier: 0BSD

using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks a genuinely static original Granny 2 asset through AWE's registered source reader and shared GLB writer.</summary>
/// <remarks>The original root animation inventory is checked before using the reader's default rest-only selection.
/// Readback compares the actual saved asset with the retained source pose. This rigid unlit fixture preserves prepared
/// normal bits as metadata; it does not qualify lit shading, raw four-slot skinning or a new game-runtime oracle.</remarks>
public sealed class Granny2StaticCorpusWriterTests(TestPaths paths)
{
    private const string RelativePath = "scenes/L00_Minigames/Javver/models/trashcan_model.GR2";
    private const string SourceHash = "1f1f4f2b053f80480b23b5ff71b868269bcc366a997f56ddebc2a113601e24d8";

    /// <summary>Retains original static-frame metadata, rigid topology, embedded texture and bounded saved deformation.</summary>
    [CorpusFact]
    public async Task LcpTrashcanWritesStaticGlbWithoutDroppingOriginalClips()
    {
        var token = TestContext.Current.CancellationToken;
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "The Lights Camera Pants corpus build is not staged.");
        var path = build.File(RelativePath);
        Assert.SkipUnless(path is not null, "The static Lights Camera Pants trashcan fixture is not staged.");
        var bytes = await File.ReadAllBytesAsync(path, token);
        Assert.Equal(77_527, bytes.Length);
        Assert.Equal(SourceHash, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var tree = Gr2TypeTree.Parse(Gr2Container.Parse(bytes, Path.GetFileName(path)));
        var originalAnimationMember = tree.RootObject["Animations"];
        Assert.Equal(Gr2MemberType.ArrayOfReferences, originalAnimationMember.Definition.Type);
        Assert.Empty(originalAnimationMember.ReadObjects());
        Assert.Empty(Gr2AnimationReader.Read(tree));

        using var temporary = new ModelExportTestDirectory();
        var output = Path.Combine(temporary.Root, "trashcan.glb");
        var options = new ModelConvertOptions();
        // All source readers and streams have retired before the registered writer receives the owned document.
        var source = await ReadAsync(build, path, output, options, token);
        Assert.Empty(source.Animations);
        Assert.Contains(source.Nodes, static node => node.Granny2Transform is not null);
        var rigidNode = Assert.Single(source.Nodes, static node => node.RigidSkinBinding is not null);
        var rigidBinding = Assert.IsType<SceneRigidSkinBinding>(rigidNode.RigidSkinBinding);
        Assert.Null(rigidNode.SkinIndex);
        Assert.True(rigidNode.LocalTransform.IsIdentity);
        Assert.Equal(SourceHash, source.SourceProvenance!.Sha256);
        Assert.Equal(1, source.Units!.MetersPerUnit);
        Assert.Equal(Vector3.UnitY, source.SourceBasis!.Up);
        Assert.True(source.SourceBasis.NormalizedByReader);
        var mesh = Assert.Single(source.Meshes);
        var primitive = Assert.Single(mesh.Primitives);
        Assert.Equal(240, primitive.Vertices.Count);
        Assert.Equal(324 * 3, primitive.Indices.Count);
        Assert.Null(primitive.SkinInfluences);
        Assert.Single(source.Images);
        Assert.True(Assert.Single(source.Materials).Unlit);
        var originalNodes = source.Nodes.ToArray();
        var originalVertices = primitive.Vertices.ToArray();
        var originalIndices = primitive.Indices.ToArray();
        var writers = ModelWorkflow.CreateWriters();
        var environment = await writers.PreflightAsync(options, token);
        var plan = writers.Plan(source, environment, options, token);
        Assert.Same(source, plan.Document);
        var result = await writers.WriteAsync(new ModelWriteRequest(plan, output), token);
        Assert.Equal(ModelItemOutcome.Converted, result.Outcome);
        Assert.True(result.BytesWritten > 0);
        Assert.Equal(0, result.Fidelity.PendingCount);

        var graph = ModelRoot.Load(output);
        Assert.Empty(graph.LogicalAnimations);
        var written = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
        Assert.Equal(originalIndices.Select(static index => (uint)index), written.GetIndices());
        Assert.Equal(originalVertices.Select(static vertex => vertex.TexCoord),
            written.GetVertexAccessor("TEXCOORD_0").AsVector2Array());
        Assert.Single(graph.LogicalImages);
        Assert.NotNull(written.Material);
        Assert.True(written.Material.Unlit);
        var retained = graph.Extras["multitoolGranny2StaticSources"]!;
        Assert.Equal(2, retained["version"]!.GetValue<int>());
        var retainedBinding = Assert.Single(retained["rigidBindings"]!.AsArray())!;
        Assert.Equal(rigidBinding.SkinIndex, retainedBinding["sourceSkin"]!.GetValue<int>());
        Assert.Equal(rigidBinding.JointIndex, retainedBinding["jointIndex"]!.GetValue<int>());
        Assert.Equal(source.Skins[rigidBinding.SkinIndex].JointNodeIndices[rigidBinding.JointIndex],
            retainedBinding["jointNode"]!.GetValue<int>());
        Assert.Equal("sourceMetadataOnly", retained["execution"]!.GetValue<string>());
        Assert.Equal(0, retained["sourceAnimationCount"]!.GetValue<int>());
        Assert.Equal(source.Nodes.Count(static node => node.Granny2Transform is not null),
            retained["nodes"]!.AsArray().Count);
        var retainedPrimitive = Assert.Single(retained["primitives"]!.AsArray())!;
        var normalOffset = retainedPrimitive["normalByteOffset"]!.GetValue<int>();
        var sourceBytes = graph.LogicalBufferViews[retained["binaryBufferView"]!.GetValue<int>()].Content.AsSpan();
        for (var vertex = 0; vertex < originalVertices.Length; vertex++)
        {
            for (var axis = 0; axis < 3; axis++)
                Assert.Equal(BitConverter.SingleToInt32Bits(originalVertices[vertex].Normal[axis]),
                    BinaryPrimitives.ReadInt32LittleEndian(sourceBytes.Slice(normalOffset + (vertex * 3 + axis) * sizeof(float), sizeof(float))));
        }
        CheckDeformation(source, graph, result.Fidelity, token);
        Assert.Equal(originalNodes, source.Nodes);
        Assert.Equal(originalVertices, primitive.Vertices);
        Assert.Equal(originalIndices, primitive.Indices);
        Assert.Empty(source.Animations);
    }

    /// <summary>Uses the same format registration, source ownership, prepared materials and explicit units as AWE conversion.</summary>
    /// <param name="build">The exact installed corpus edition.</param><param name="path">Its original static asset.</param>
    /// <param name="output">The final output path captured by the workflow.</param><param name="options">Shared writer options.</param>
    /// <param name="token">Cancellation for source reads and preparation.</param>
    /// <returns>The complete owned document after source, cache and stream disposal.</returns>
    private static async Task<ModelDocument> ReadAsync(CorpusBuild build, string path, string output,
        ModelConvertOptions options, CancellationToken token)
    {
        await using var source = new FolderAssetSource(build.InstalledDir);
        var input = ModelWorkflow.CreateFileInput(source, build.InstalledDir, path);
        var request = ModelWorkflow.CreateConversionRequest([input], output, options, 1, token);
        await using var stream = await input.Source.OpenReadAsync(token);
        await using var cache = new AseModelReadCache();
        var read = ModelWorkflow.CreateReaders().GetReader("awt.gr2").Read(input.Source,
            new ModelReadContext(input.Source, stream, cache, ModelNativeDetail.Full, request.AppOptions), token);
        Assert.Equal(input.Source.Reference.ToString(), read.Document.SourceIdentity);
        Assert.Equal(input.Source.Reference, read.Coverage.Source);
        Assert.Contains(read.Document.NativeStates, state => state.Kind == "awt.granny.source" &&
            state.SourceLocation?.AssetReference == input.Source.Reference);
        return read.Document;
    }

    /// <summary>Checks every rigid vertex against saved geometry and verifies that the actual source normal evaluator is unlit.</summary>
    /// <param name="source">The unchanged source document with original raw frames.</param>
    /// <param name="graph">The validated saved GLB.</param><param name="fidelity">Completed source-conversion evidence.</param>
    /// <param name="token">Cancellation for source pose preparation.</param>
    private static void CheckDeformation(ModelDocument source, ModelRoot graph, ModelFidelityReport fidelity,
        CancellationToken token)
    {
        var evaluator = ScenePoseEvaluator.CreateSourceSpace(source, token);
        var pose = evaluator.CreateWorkspace(source.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        var instance = Assert.Single(pose.Instances);
        Assert.Null(instance.SkinIndex);
        var normalEvaluator = new SceneNormalEvaluator(source, cancellationToken: token);
        var normalWorkspace = normalEvaluator.CreateWorkspace(pose, token);
        normalEvaluator.Evaluate(pose, normalWorkspace, token);
        Assert.Equal(SceneNormalStatus.Unlit, normalWorkspace.GetStatus(0));
        var node = graph.LogicalNodes[instance.NodeIndex];
        var written = Assert.Single(node.Mesh.Primitives);
        var positions = written.GetVertexAccessor("POSITION").AsVector3Array();
        var expected = pose.GetWorldPositions(0).Span;
        Assert.Equal(expected.Length, positions.Count);
        double maximumPositionError = 0;
        for (var vertex = 0; vertex < expected.Length; vertex++)
        {
            token.ThrowIfCancellationRequested();
            var actual = Vector3.Transform(positions[vertex], node.WorldMatrix);
            maximumPositionError = Math.Max(maximumPositionError, Vector3.Distance(expected[vertex], actual));
        }
        Assert.InRange(maximumPositionError, 0,
            RequireBound(fidelity, "transform/granny2-static-position", .0005).ObservedError!.Value);
        // This checks the writer's numerical contract, not an independent lighting comparison for an unlit material.
        RequireBound(fidelity, "transform/granny2-static-normal", .1);
    }

    /// <summary>Requires completed numerical evidence under the unchanged writer allowance.</summary>
    /// <param name="report">The completed conversion report.</param><param name="feature">The original-source feature.</param>
    /// <param name="limit">The unchanged supported error allowance.</param>
    /// <returns>The reported bound for comparison with independently measured output where applicable.</returns>
    private static ModelFidelityBounds RequireBound(ModelFidelityReport report, string feature, double limit)
    {
        var row = Assert.Single(report.Rows, row => row.FeatureId == feature);
        Assert.NotNull(row.Bounds);
        Assert.True(row.Bounds.IsWithinLimit);
        Assert.Equal(limit, row.Bounds.MaximumError);
        return row.Bounds;
    }
}
