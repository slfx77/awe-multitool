// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Exercises explicit two-source composition without game parsing, file IO, decoders or guessed clothing state.</summary>
public sealed class BfbbOutfitAppearanceTests
{
    /// <summary>Exact authored names retarget a reordered outfit palette while both source scopes and base clips survive.</summary>
    [Fact]
    public void ReorderedPaletteKeepsBaseAndOriginalOutfitResources()
    {
        var body = Source("base", false);
        var outfit = Source("outfit4", true);
        var result = BfbbOutfitAppearance.Compose("actor", "script-occurrence:9:sb:outfit4", body, outfit,
            TestContext.Current.CancellationToken);
        Assert.Equal("awt.bfbb.appearance", result.SourceFormat);
        Assert.Equal("script-occurrence:9:sb:outfit4", result.SourceIdentity);
        Assert.Equal(2, result.Meshes.Count);
        Assert.Equal(2, result.Materials.Count);
        Assert.Equal(body.Materials[0].Name, result.Materials[0].Name);
        Assert.Equal(body.Materials[0].BaseColor, result.Materials[0].BaseColor);
        Assert.Equal("outfit4-material", result.Materials[1].Name);
        Assert.Equal(body.Animations[0].ExtrasJson, Assert.Single(result.Animations).ExtrasJson);
        var baseSkin = result.Skins[0];
        var mapped = result.Skins[1];
        Assert.Equal(baseSkin.JointNodeIndices[1], mapped.JointNodeIndices[0]);
        Assert.Equal(baseSkin.JointNodeIndices[0], mapped.JointNodeIndices[1]);
        Assert.Equal(outfit.Skins[0].InverseBindMatrices, mapped.InverseBindMatrices);
        Assert.Equal(outfit.Skins[0].ExtrasJson, mapped.ExtrasJson);
        Assert.Equal(2, outfit.Skins[0].JointNodeIndices[0]);
        Assert.Equal("base", body.SourceIdentity);
        Assert.Equal("outfit4", outfit.SourceIdentity);
        using var extras = JsonDocument.Parse(Assert.IsType<string>(result.ExtrasJson));
        var binding = extras.RootElement.GetProperty("aweBfbbOutfitBinding");
        Assert.Equal("base", binding.GetProperty("baseSource").GetString());
        Assert.Equal("outfit4", binding.GetProperty("outfitSource").GetString());
    }

    /// <summary>Each explicit replacement starts from the same original base, and an earlier result cannot accumulate outfits.</summary>
    [Fact]
    public void NewSelectionReplacesRatherThanAccumulatesOutfits()
    {
        var body = Source("base", false);
        var first = BfbbOutfitAppearance.Compose("actor", "script:outfit4", body, Source("outfit4", true),
            TestContext.Current.CancellationToken);
        var second = BfbbOutfitAppearance.Compose("actor", "script:outfitpi", body, Source("outfitpi", true),
            TestContext.Current.CancellationToken);
        Assert.Equal(2, first.Meshes.Count);
        Assert.Equal(2, second.Meshes.Count);
        Assert.DoesNotContain(second.Meshes, static mesh => mesh.Name == "outfit4-mesh");
        Assert.Contains(second.Meshes, static mesh => mesh.Name == "outfitpi-mesh");
        var error = Assert.Throws<NotSupportedException>(() => BfbbOutfitAppearance.Compose("actor", "bad-accumulation",
            first, Source("outfitpi", true), TestContext.Current.CancellationToken));
        Assert.StartsWith("BFBB explicit outfit:", error.Message);
        Assert.Single(body.Meshes);
    }

    /// <summary>Nonidentity source inverses and matching nonidentity placements cancel exactly at rest after retargeting.</summary>
    [Fact]
    public void MatchingNonidentityBindsAndPlacementKeepWorldPositions()
    {
        var result = BfbbOutfitAppearance.Compose("actor", "script:outfit4", Source("base", false),
            Source("outfit4", true), TestContext.Current.CancellationToken);
        Assert.NotEqual(Matrix4x4.Identity, result.Skins[1].InverseBindMatrices[0]);
        var evaluator = ScenePoseEvaluator.CreateSourceSpace(result, TestContext.Current.CancellationToken);
        var workspace = evaluator.CreateWorkspace(result.DefaultSceneIndex, TestContext.Current.CancellationToken);
        evaluator.EvaluateRest(workspace, TestContext.Current.CancellationToken);
        var expected = new Vector3(11, 21, 30);
        Assert.Equal(expected, workspace.GetWorldPositions(0).Span[0]);
        Assert.Equal(expected, workspace.GetWorldPositions(1).Span[0]);
        evaluator.EvaluateClip(workspace, 0, .5f, TestContext.Current.CancellationToken);
        var animated = new Vector3(13, 21, 30);
        Assert.Equal(animated, workspace.GetWorldPositions(0).Span[0]);
        Assert.Equal(animated, workspace.GetWorldPositions(1).Span[0]);
    }

    /// <summary>Unrepresentable names, missing source metadata and independent clips refuse instead of being discarded.</summary>
    [Theory]
    [InlineData("unmatched")]
    [InlineData("duplicate")]
    [InlineData("missing-names")]
    [InlineData("outfit-clip")]
    public void UnsupportedBindingsRefuseWithoutMutatingBase(string problem)
    {
        var body = Source("base", false);
        var error = Assert.Throws<NotSupportedException>(() => BfbbOutfitAppearance.Compose("actor", "script:outfit4",
            body, Source("outfit4", true, problem), TestContext.Current.CancellationToken));
        Assert.StartsWith("BFBB explicit outfit:", error.Message);
        Assert.Single(body.Skins);
        Assert.Single(body.Meshes);
        Assert.Equal(1, body.Skins[0].JointNodeIndices[0]);
    }

    /// <summary>Exact-name dictionaries cannot override the engine's first ASCII-case-insensitive match.</summary>
    [Fact]
    public void AsciiCaseCollisionsRejectEvenWhenExactNamesWouldMatch()
    {
        var error = Assert.Throws<NotSupportedException>(() => BfbbOutfitAppearance.Compose("actor", "script:outfit4",
            Source("base", false, "ascii-collision"), Source("outfit4", true, "ascii-collision"),
            TestContext.Current.CancellationToken));
        Assert.Contains("ASCII case folding", error.Message);
    }
    /// <summary>The engine combines the outfit inverse with the base world without requiring equal source binds or placements.</summary>
    [Theory]
    [InlineData("bind", 10f)]
    [InlineData("placement", 11f)]
    [InlineData("frame", 11f)]
    public void DifferentSourceBindOrFrameUsesOriginalInverseAndBaseAnimation(string difference, float expectedX)
    {
        var outfit = Source("outfit4", true, difference);
        var appearance = BfbbOutfitAppearance.Compose("actor", "script:outfit4", Source("base", false), outfit,
            TestContext.Current.CancellationToken);
        Assert.Equal(outfit.Skins[0].InverseBindMatrices, appearance.Skins[1].InverseBindMatrices);
        var evaluator = ScenePoseEvaluator.CreateSourceSpace(appearance, TestContext.Current.CancellationToken);
        var workspace = evaluator.CreateWorkspace(appearance.DefaultSceneIndex, TestContext.Current.CancellationToken);
        evaluator.EvaluateRest(workspace, TestContext.Current.CancellationToken);
        Assert.Equal(new Vector3(expectedX, 21, 30), workspace.GetWorldPositions(1).Span[0]);
        evaluator.EvaluateClip(workspace, 0, .5f, TestContext.Current.CancellationToken);
        Assert.Equal(new Vector3(expectedX + 2, 21, 30), workspace.GetWorldPositions(1).Span[0]);
    }

    /// <summary>Case-only names use the original engine ASCII comparison while retaining the original source spelling.</summary>
    [Fact]
    public void AsciiCaseDifferenceResolvesTheUniqueBaseJoint()
    {
        var outfit = Source("outfit4", true, "case");
        var appearance = BfbbOutfitAppearance.Compose("actor", "script:outfit4", Source("base", false), outfit,
            TestContext.Current.CancellationToken);
        Assert.Equal(appearance.Skins[0].JointNodeIndices[1], appearance.Skins[1].JointNodeIndices[0]);
        Assert.Equal(outfit.Skins[0].ExtrasJson, appearance.Skins[1].ExtrasJson);
    }

    /// <summary>A canceled request publishes nothing and preserves the exact admission token.</summary>
    [Fact]
    public void PreCanceledSelectionPreservesOriginalToken()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();
        var error = Assert.Throws<OperationCanceledException>(() => BfbbOutfitAppearance.Compose("actor", "script:outfit4",
            Source("base", false), Source("outfit4", true), cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    /// <summary>Builds independent two-bone native sources with authored names distinct from identical presentation labels.</summary>
    /// <param name="identity">Exact source identity and resource prefix.</param>
    /// <param name="outfit">Whether palette order is child/root instead of root/child.</param>
    /// <param name="problem">An explicit unsupported condition; no corpus bytes are modified or required.</param>
    /// <returns>An immutable native scene with exact source frames, three vertices, one skin and one material.</returns>
    private static ModelDocument Source(string identity, bool outfit, string? problem = null)
    {
        var frame = new SceneGranny2Frame(new SceneGrannySrt(new Vector3(2, 0, 0),
            problem == "frame" ? new Quaternion(0, 0, 0, .95f) : Quaternion.Identity, Matrix4x4.Identity),
            SceneGranny2TransformComponents.Translation, SceneGranny2Precision.Pc24);
        var child = new SceneGranny2Frame(new SceneGrannySrt(new Vector3(0, 3, 0), Quaternion.Identity,
            Matrix4x4.Identity), SceneGranny2TransformComponents.Translation, SceneGranny2Precision.Pc24);
        SceneNode[] nodes =
        [
            new("placement", Matrix4x4.CreateTranslation(problem == "placement" ? 11 : 10, 20, 30), [1, 3]),
            new("same-display-label", frame, [2]),
            new("same-display-label", child),
            new("mesh", Matrix4x4.Identity, meshIndex: 0, skinIndex: 0)
        ];
        int[] joints = outfit ? [2, 1] : [1, 2];
        Matrix4x4[] inverse = outfit
            ? [Matrix4x4.CreateTranslation(-2, -3, 0), Matrix4x4.CreateTranslation(-2, 0, 0)]
            : [Matrix4x4.CreateTranslation(-2, 0, 0), Matrix4x4.CreateTranslation(-2, -3, 0)];
        if (problem == "bind") inverse[0] = Matrix4x4.CreateTranslation(-3, -3, 0);
        string[] names = problem switch
        {
            "duplicate" => ["root", "root"],
            "ascii-collision" => outfit ? ["ROOT", "root"] : ["root", "ROOT"],
            "unmatched" => ["missing", "root"],
            "case" => ["Child", "root"],
            _ => outfit ? ["child", "root"] : ["root", "child"]
        };
        var nameRows = new JsonArray();
        foreach (var name in names) nameRows.Add(JsonValue.Create(name));
        var skin = new SceneSkin("same-skin-label", joints, inverse, 1,
            problem == "missing-names" ? null : new JsonObject { ["aweJointNames"] = nameRows }.ToJsonString());
        var influences = SceneSkinInfluences.FromGranny2FourWeightSse(
            [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0]);
        var primitive = new ScenePrimitive(identity,
            [new SceneVertex(new Vector3(1, 1, 0), Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new SceneVertex(new Vector3(2, 1, 0), Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new SceneVertex(new Vector3(1, 2, 0), Vector3.UnitZ, Vector4.One, Vector2.UnitY)],
            [0, 1, 2], 0, skinInfluences: influences);
        var moving = new SceneGranny2SrtCurve(frame.Transform,
            new SceneGrannyCurve(0, 3, [0], [4, 0, 0]), null, null,
            SceneGranny2Precision.Pc24, SceneGranny2Precision.Pc53, TestContext.Current.CancellationToken);
        SceneAnimation[] clips = !outfit || problem == "outfit-clip"
            ? [new SceneAnimation("same-clip-label", [], extrasJson: "{\"sourceClip\":7}",
                matrixTracks: [new SceneMatrixTrack(1, moving)], durationSeconds: 1)] : [];
        return new ModelDocument("Granny2", identity, [new SceneDefinition("main", [0])], nodes,
            [new SceneMesh(identity + "-mesh", [primitive])], [new SceneMaterial(identity + "-material", Vector4.One)],
            animations: clips, sourceIdentity: identity, skins: [skin], units: SceneUnits.Unknown);
    }
}
