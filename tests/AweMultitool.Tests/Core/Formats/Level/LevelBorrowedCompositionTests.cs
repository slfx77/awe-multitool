// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Exercises composed level preparation against a retained source, including discovery cancellation and source ownership.</summary>
public sealed class LevelBorrowedCompositionTests
{
    /// <summary>Both scenario policies use the retained occurrence after pathname replacement and publish independent geometry.</summary>
    /// <param name="explicitScenario">Whether the caller selects the registered population or requests implicit resolution.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BorrowedCompositionMatchesOwnedPreparationAndSurvivesPathReplacement(bool explicitScenario)
    {
        using var fixture = new OmtThumbnailFixture();
        var path = WriteContainer(fixture);
        var entityPath = Path.Combine(fixture.Root, "fixture.gam");
        File.WriteAllBytes(entityPath, [84, 69, 83, 84, 0, 0, 0, 0]); // TEST, zero original GAM objects.
        var token = TestContext.Current.CancellationToken;
        var registered = Assert.Single(LevelAssembler.Scenarios(path, token));
        var scenario = explicitScenario ? registered : null;
        var options = new LevelAssemblyOptions { IncludeSky = false };
        var expected = LevelAssembler.Prepare(path, scenario, options, token);
        using var source = OmSceneSource.Open(path, cancellationToken: token);
        File.Move(path, Path.Combine(fixture.Root, "retained.omt"));
        File.WriteAllBytes(path, [0]);

        var actual = LevelAssembler.Prepare(source, scenario, options, token);

        var scene = Assert.IsType<ModelDocument>(actual.Preparation.SharedScene);
        var expectedScene = Assert.IsType<ModelDocument>(expected.Preparation.SharedScene);
        Assert.Null(actual.Preparation.Document);
        Assert.Same(scene, actual.Composition!.Document);
        Assert.Same(scene, actual.Timeline!.Document);
        Assert.Equal(registered, actual.Scenario);
        Assert.Equal(expected.EntityCount, actual.EntityCount);
        Assert.Equal(expected.MeshCount, actual.MeshCount);
        Assert.Equal(expected.TextureCount, actual.TextureCount);
        Assert.Equal(expected.Warnings, actual.Warnings);
        Assert.Equal(2, actual.Preparation.Triangles);
        Assert.Equal(Positions(expectedScene), Positions(scene));
        Assert.All(scene.Meshes.SelectMany(static mesh => mesh.Primitives), primitive =>
            Assert.Equal(new Vector3(1, 2, -6), primitive.Vertices[0].Position));
        var pixels = scene.Images.Select(static image => image.CopyContent()).ToArray();
        AssertReadable(source, token);
        source.Dispose();
        File.Delete(entityPath);
        Assert.Equal(Positions(expectedScene), Positions(scene));
        for (var index = 0; index < pixels.Length; index++)
            Assert.Equal(pixels[index], scene.Images[index].CopyContent());
        using var exclusive = File.Open(Path.Combine(fixture.Root, "retained.omt"), FileMode.Open,
            FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Either canceled lifetime wins before an invalid scenario can trigger companion discovery or validation.</summary>
    /// <param name="cancelSource">Whether the retained source lifetime, rather than the individual operation, is canceled.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothLifetimesCancelBeforeScenarioDiscovery(bool cancelSource)
    {
        using var fixture = new OmtThumbnailFixture();
        var path = WriteContainer(fixture);
        using var sourceLifetime = new CancellationTokenSource();
        using var operationLifetime = new CancellationTokenSource();
        using var source = OmSceneSource.Open(path, cancellationToken: sourceLifetime.Token);
        (cancelSource ? sourceLifetime : operationLifetime).Cancel();
        var absent = new LevelScenario(Path.Combine(fixture.Root, "absent.omt"),
            Path.Combine(fixture.Root, "absent.gam"));

        var failure = Assert.Throws<OperationCanceledException>(() =>
            LevelAssembler.Prepare(source, absent, new(), operationLifetime.Token));

        Assert.True(failure.CancellationToken.IsCancellationRequested);
        if (!cancelSource) AssertReadable(source, TestContext.Current.CancellationToken);
    }

    /// <summary>A valid population belonging to another container cannot substitute for the caller's retained source.</summary>
    [Fact]
    public void MismatchedRegisteredScenarioLeavesBorrowedSourceOpen()
    {
        using var fixture = new OmtThumbnailFixture();
        var path = WriteContainer(fixture);
        var otherPath = Path.Combine(fixture.Root, "other.omt");
        File.WriteAllBytes(otherPath, OmtNativePreviewAdmissionTests.Container(fixture.Payload));
        File.WriteAllBytes(Path.Combine(fixture.Root, "other.gam"), [84, 69, 83, 84, 0, 0, 0, 0]);
        var token = TestContext.Current.CancellationToken;
        var otherScenario = Assert.Single(LevelAssembler.Scenarios(otherPath, token));
        using var source = OmSceneSource.Open(path, cancellationToken: token);

        var failure = Assert.Throws<ArgumentException>(() => LevelAssembler.Prepare(source, otherScenario, new(), token));

        Assert.Contains("different OMT container", failure.Message, StringComparison.Ordinal);
        AssertReadable(source, token);
    }

    /// <summary>Writes the established synthetic OMT with two visible triangles and one embedded canvas.</summary>
    /// <param name="fixture">The existing owner of the isolated test directory and encoded canvas.</param>
    /// <returns>The exact original source path.</returns>
    private static string WriteContainer(OmtThumbnailFixture fixture)
    {
        var path = Path.Combine(fixture.Root, "fixture.omt");
        File.WriteAllBytes(path, OmtNativePreviewAdmissionTests.Container(fixture.Payload));
        return path;
    }

    /// <summary>Checks that the caller can still admit a new bounded cursor after preparation returns or fails.</summary>
    /// <param name="source">The caller-owned source whose ownership must be preserved.</param>
    /// <param name="token">The still-active test lifetime.</param>
    private static void AssertReadable(OmSceneSource source, CancellationToken token)
    {
        using var cursor = source.OpenRead(source.Entries[0], token);
        Assert.NotEqual(-1, cursor.ReadByte());
    }

    /// <summary>Reads actual public evaluator positions so equality includes the composed placement transforms.</summary>
    /// <param name="scene">The completed immutable source scene.</param>
    /// <returns>World-space vertices in the evaluator's deterministic draw order.</returns>
    private static Vector3[] Positions(ModelDocument scene)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateRest(pose, token);
        return Enumerable.Range(0, pose.Instances.Count)
            .SelectMany(index => pose.GetWorldPositions(index).ToArray()).ToArray();
    }
}
