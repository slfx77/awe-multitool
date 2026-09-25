// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks indexed AWE aliases through actual GLB encoding and native preparation.</summary>
public sealed class AweGlbIndexedMatrixAliasTests
{
    /// <summary>Source indices retain distinct matrix clips despite repeated matrix or standard labels.</summary>
    /// <param name="firstName">The matrix-only source label.</param>
    /// <param name="standardName">The independent standard clip label.</param>
    /// <param name="lastName">The combined matrix and standard clip label.</param>
    [Theory]
    [InlineData("matrix", "standard", "matrix")]
    [InlineData("same", "same", "combined")]
    [InlineData("same", "same", "same")]
    public void IndexedAliasesPreserveDuplicateLabelsAndOriginalClipOrder(
        string firstName, string standardName, string lastName)
    {
        var source = Document(firstName, standardName, lastName);
        var graph = Export(source);
        var aliases = Aliases(graph);
        Assert.Equal(0, aliases[0]!["clip"]!.GetValue<int>());
        Assert.Null(aliases[0]!["animation"]);
        Assert.Equal(2, aliases[1]!["clip"]!.GetValue<int>());
        Assert.Equal(1, aliases[1]!["animation"]!.GetValue<int>());
        AssertEquivalent(source, Import(graph));

        // Alias enumeration order has no authority over the canonical source collection.
        var first = aliases[0]!;
        aliases.RemoveAt(0);
        aliases.Add(first);
        AssertEquivalent(source, Import(graph));
    }

    /// <summary>A supplied invalid source index cannot be repaired by the alias's otherwise matching label.</summary>
    /// <param name="defect">The explicit foreign, repeated, malformed or contradictory source identity.</param>
    [Theory]
    [InlineData("standard-only")]
    [InlineData("out-of-range")]
    [InlineData("negative")]
    [InlineData("null")]
    [InlineData("fractional")]
    [InlineData("duplicate")]
    [InlineData("swapped")]
    [InlineData("name")]
    public void InvalidExplicitIndicesCannotFallBackToMatchingNames(string defect)
    {
        var graph = Export(Document("matrix-only", "standard", "combined"));
        var aliases = Aliases(graph);
        switch (defect)
        {
            case "standard-only": aliases[0]!["clip"] = 1; break;
            case "out-of-range": aliases[0]!["clip"] = 3; break;
            case "negative": aliases[0]!["clip"] = -1; break;
            case "null": aliases[0]!["clip"] = null; break;
            case "fractional": aliases[0]!["clip"] = 0.5; break;
            case "duplicate": aliases[1]!["clip"] = 0; break;
            case "swapped": aliases[0]!["clip"] = 2; aliases[1]!["clip"] = 0; break;
            case "name": aliases[0]!["name"] = "combined"; break;
            default: throw new ArgumentOutOfRangeException(nameof(defect));
        }

        Assert.Throws<InvalidDataException>(() => Import(graph));
    }

    /// <summary>Older unique indexless aliases still bind correctly beside indexed aliases or as a complete collection.</summary>
    /// <param name="allIndexless">Whether both aliases use the old name-bound representation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UniqueIndexlessAliasesRetainCompatibility(bool allIndexless)
    {
        var source = Document("matrix-only", "standard", "combined");
        var graph = Export(source);
        var aliases = Aliases(graph);
        aliases[0]!.AsObject().Remove("clip");
        if (allIndexless) aliases[1]!.AsObject().Remove("clip");

        AssertEquivalent(source, Import(graph));
    }

    /// <summary>An indexless alias remains ambiguous after a same-named indexed alias has already been consumed.</summary>
    [Fact]
    public void IndexlessDuplicateNameCannotBindTheRemainingClip()
    {
        var graph = Export(Document("matrix", "standard", "matrix"));
        Aliases(graph)[1]!.AsObject().Remove("clip");

        var failure = Assert.Throws<InvalidDataException>(() => Import(graph));

        Assert.Contains("unique nonempty canonical name", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>The legacy matrix-only name collision remains invalid when its alias does not carry source identity.</summary>
    [Fact]
    public void IndexlessMatrixAliasCannotCollideWithAStandardLabel()
    {
        var graph = Export(Document("same", "same", "combined"));
        Aliases(graph)[0]!.AsObject().Remove("clip");

        var failure = Assert.Throws<InvalidDataException>(() => Import(graph));

        Assert.Contains("collides with a standard animation", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>Exports through AWE's deferred production encoder before reopening a mutable graph for controlled mutations.</summary>
    /// <param name="source">The normalized scene retaining distinct source clips.</param>
    /// <returns>The real encoded graph, including canonical metadata and generated AWE aliases.</returns>
    private static ModelRoot Export(ModelDocument source)
    {
        var token = TestContext.Current.CancellationToken;
        var preparation = ModelPreviewPreparation.FromScene(source, 1, token);
        return ModelRoot.ParseGLB(Assert.IsType<byte[]>(preparation.GetGlb(token).Glb));
    }

    /// <summary>Returns the generated compatibility collection while leaving canonical declarations untouched.</summary>
    private static JsonArray Aliases(ModelRoot graph) => graph.Extras!["aweMatrixAnimations"]!["clips"]!.AsArray();

    /// <summary>Writes actual binary accessors and runs the same admission path as an opened GLB asset.</summary>
    /// <param name="graph">The exported graph with optionally changed compatibility metadata.</param>
    /// <returns>The native scene only after Shared and AWE metadata admission succeed.</returns>
    private static ModelDocument Import(ModelRoot graph)
    {
        using var stream = new MemoryStream();
        graph.WriteGLB(stream);
        var preparation = ModelPreviewPreparation.FromGlb(stream.ToArray(), "indexed aliases", null,
            TestContext.Current.CancellationToken);
        Assert.Null(preparation.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(preparation.SharedScene);
    }

    /// <summary>Checks source identity and exact authored matrix samples without resolving clips by label.</summary>
    private static void AssertEquivalent(ModelDocument expected, ModelDocument actual)
    {
        Assert.Equal(expected.Animations.Count, actual.Animations.Count);
        for (var index = 0; index < expected.Animations.Count; index++)
        {
            var first = expected.Animations[index];
            var second = actual.Animations[index];
            Assert.Equal(first.Name, second.Name);
            Assert.Equal(first.DurationSeconds, second.DurationSeconds);
            Assert.Equal(first.TransformTracks.Count, second.TransformTracks.Count);
            Assert.Equal(first.MatrixTracks.Count, second.MatrixTracks.Count);
            for (var track = 0; track < first.MatrixTracks.Count; track++)
            {
                Assert.Equal(first.MatrixTracks[track].NodeIndex, second.MatrixTracks[track].NodeIndex);
                Assert.Equal(first.MatrixTracks[track].Times, second.MatrixTracks[track].Times);
                Assert.Equal(first.MatrixTracks[track].Matrices, second.MatrixTracks[track].Matrices);
                Assert.Equal(first.MatrixTracks[track].Interpolation, second.MatrixTracks[track].Interpolation);
            }
        }
    }

    /// <summary>Creates source-ordered matrix-only, standard-only and combined clips with deliberately independent labels.</summary>
    private static ModelDocument Document(string firstName, string standardName, string lastName)
    {
        var primitive = new ScenePrimitive("triangle",
            [new SceneVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
             new SceneVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.Zero),
             new SceneVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.Zero)], [0, 1, 2]);
        SceneAnimation[] clips =
        [
            new(firstName, [], matrixTracks: [new SceneMatrixTrack(1, [0, 1],
                [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, 1, 0)], SceneMatrixInterpolation.NextKey)],
                durationSeconds: 1),
            new(standardName, [], transformTracks: [new SceneTransformTrack(0, SceneTransformProperty.Translation,
                [0, 1], [0, 0, 0, 2, 0, 0])], durationSeconds: 1),
            new(lastName, [], transformTracks: [new SceneTransformTrack(0, SceneTransformProperty.Translation,
                [0, 1], [0, 0, 0, 3, 0, 0])],
                matrixTracks: [new SceneMatrixTrack(1, [0, 1],
                    [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, 4, 0)], SceneMatrixInterpolation.NextKey)],
                durationSeconds: 1)
        ];
        return new ModelDocument("AWE-test", "indexed aliases", [new SceneDefinition("scene", [0])],
            [new SceneNode("parent", new SceneTrs(Vector3.Zero, Quaternion.Identity, Vector3.One), [1]),
             new SceneNode("matrix child", Matrix4x4.Identity, meshIndex: 0)],
            [new SceneMesh("mesh", [primitive])], animations: clips);
    }
}
