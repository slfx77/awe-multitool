// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Mesh;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Exercises direct prop preparation through the Levels entry point without changing whole-level assembly.</summary>
public sealed class LevelPreviewPreparationTests
{
    /// <summary>A prepared prop owns native geometry and image bytes before source retirement and later lazy export.</summary>
    [Fact]
    public void PropOwnsSharedGeometryAndImagesAfterSourceRetirement()
    {
        using var fixture = new OmtThumbnailFixture();
        var path = Write(fixture, OmtNativePreviewAdmissionTests.Container(fixture.Payload));
        var token = TestContext.Current.CancellationToken;
        using (var callerSource = OmSceneSource.Open(path, cancellationToken: token))
        {
            var result = LevelPreviewBuilder.Prepare(path, null, 1, new(), token);
            Assert.Null(result.Preparation.Document);
            var scene = Assert.IsType<ModelDocument>(result.Preparation.SharedScene);
            Assert.Equal(1, result.Preparation.Triangles);
            Assert.Equal(1, result.MeshCount);
            Assert.Equal(0, result.EntityCount);
            Assert.Equal(0, result.SpriteCount);
            Assert.Equal(1, result.TextureCount);
            Assert.Empty(result.Warnings);
            Assert.NotEmpty(scene.Diagnostics);
            var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
            Assert.Equal(new Vector3(1, 2, -6), primitive.Vertices[0].Position);
            Assert.Equal(Vector3.UnitZ, primitive.Vertices[0].Normal);
            Assert.Equal(new Vector2(0, 0), primitive.Vertices[0].TexCoord);
            Assert.Equal(3, primitive.Indices.Count);
            Assert.True(Assert.Single(scene.Materials).Unlit);
            var pixels = Assert.Single(scene.Images).CopyContent();
            Assert.NotEmpty(pixels);
            using (var cursor = callerSource.OpenRead(callerSource.Entries[0], token))
                Assert.True(cursor.CanRead);
            callerSource.Dispose();
            // No source handle or delayed parser read may survive preparation.
            using (var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.True(exclusive.CanWrite);
            File.Delete(path);
            Array.Fill(fixture.Payload, (byte)0);
            Assert.Equal(pixels, scene.Images[0].CopyContent());
            var exported = result.Preparation.GetExportGlb(token);
            Assert.Equal(1, exported.Triangles);
            Assert.NotNull(exported.Glb);
            var graph = ModelRoot.ParseGLB(exported.Glb);
            var encoded = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
            Assert.Equal(primitive.Vertices.Select(static vertex => vertex.Position).ToArray(),
                encoded.GetVertexAccessor("POSITION").AsVector3Array().ToArray());
            Assert.Equal(pixels, Assert.Single(graph.LogicalImages).Content.Content.ToArray());
            Assert.Same(exported.Glb, result.Preparation.GetGlb(token).Glb);
            Assert.Same(scene, result.Preparation.SharedScene);
        }
    }

    /// <summary>All-entry ordinals distinguish duplicate IDs, while ID-only requests continue to reject ambiguity.</summary>
    [Fact]
    public void ExactOrdinalSelectsDuplicateShapeWithoutChangingIdOnlyBehavior()
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(fixture.Payload);
        var second = OmtFile.ReadStrict(bytes, TestContext.Current.CancellationToken).SourceEntries[1];
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(second.RecordOffset), 1);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(second.Offset + 50), 9f);
        var path = Write(fixture, bytes);
        var token = TestContext.Current.CancellationToken;
        var first = LevelPreviewBuilder.Prepare(path, null, 1, new(), token, 0).Preparation.SharedScene!;
        var selected = LevelPreviewBuilder.Prepare(path, null, 1, new(), token, 1).Preparation.SharedScene!;
        var ordinalOnly = LevelPreviewBuilder.Prepare(path, null, null, new(), token, 1).Preparation.SharedScene!;
        Assert.Equal(1f, first.Meshes[0].Primitives[0].Vertices[0].Position.X);
        Assert.Equal(9f, selected.Meshes[0].Primitives[0].Vertices[0].Position.X);
        Assert.Equal(selected.SourceIdentity, ordinalOnly.SourceIdentity);
        Assert.NotEqual(first.SourceIdentity, selected.SourceIdentity);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"{Path.GetFullPath(path)}/omt-shape:1"), selected.SourceIdentity);
        Assert.Throws<InvalidOperationException>(() => LevelPreviewBuilder.Prepare(path, null, 1, new(), token));
        Assert.Throws<InvalidOperationException>(() => LevelPreviewBuilder.Build(path, null, 1, new(), token));
        Assert.Throws<InvalidDataException>(() => LevelPreviewBuilder.Prepare(path, null, 2, new(), token, 1));
        Assert.Throws<InvalidDataException>(() => LevelPreviewBuilder.Prepare(path, null, null, new(), token, -1));
        Assert.Throws<InvalidDataException>(() => LevelPreviewBuilder.Prepare(path, null, null, new(), token, 4));
        Assert.Throws<InvalidDataException>(() => LevelPreviewBuilder.Prepare(path, null, null, new(), token, 999));
        var failure = Assert.Throws<InvalidDataException>(() => LevelPreviewBuilder.Prepare(path, null, 99, new(), token));
        Assert.Equal("OMT shape 99 is absent from fixture.omt.", failure.Message);
        Assert.Throws<ArgumentException>(() => LevelPreviewBuilder.Prepare(path,
            new LevelScenario(path, "missing.gam"), null, new(), token, 1));
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Collision visibility changes drawable geometry while keeping the selected-prop count and identity.</summary>
    /// <param name="includeCollision">Whether the unlinked collision polygon becomes visible.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CollisionTogglePreservesSelectedProp(bool includeCollision)
    {
        using var fixture = new OmtThumbnailFixture();
        var path = Write(fixture, OmtNativePreviewAdmissionTests.Container([]));
        var token = TestContext.Current.CancellationToken;
        var result = LevelPreviewBuilder.Prepare(path, null, 3, new() { IncludeCollision = includeCollision }, token);
        var scene = Assert.IsType<ModelDocument>(result.Preparation.SharedScene);
        Assert.Null(result.Preparation.Document);
        Assert.Single(scene.Nodes);
        Assert.Equal(1, result.MeshCount);
        Assert.Equal(0, result.TextureCount);
        Assert.Empty(result.Warnings);
        Assert.Equal(includeCollision ? 1 : 0, result.Preparation.Triangles);
        Assert.Equal(includeCollision ? 1 : 0, scene.Meshes.Count);
        if (includeCollision)
        {
            var material = Assert.Single(scene.Materials);
            Assert.True(material.Unlit);
            Assert.True(material.DoubleSided);
            Assert.Equal(Vector4.One, material.BaseColor);
        }
        else Assert.Null(result.Preparation.GetGlb(token).Glb);
    }

    /// <summary>Cancellation wins before nonexistent input access and retains the caller's exact token.</summary>
    [Fact]
    public void CanceledPreparationDoesNotOpenInput()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "absent.omt");
        var failure = Assert.Throws<OperationCanceledException>(() =>
            LevelPreviewBuilder.Prepare(path, null, 1, new(), cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    /// <summary>Whole levels retain the existing assembler's legacy document, counters, warnings and geometry.</summary>
    [Fact]
    public void WholeLevelRetainsExistingAssemblyRoute()
    {
        using var fixture = new OmtThumbnailFixture();
        var path = Write(fixture, OmtNativePreviewAdmissionTests.Container(fixture.Payload));
        var token = TestContext.Current.CancellationToken;
        var options = new LevelAssemblyOptions { IncludeSky = false };
        var expected = LevelPreviewBuilder.Build(path, null, null, options, token);
        var actual = LevelPreviewBuilder.Prepare(path, null, null, options, token);
        Assert.Null(actual.Preparation.SharedScene);
        var document = Assert.IsType<AweMultitool.Core.Formats.Mesh.Conversion.LegacyModelDocument>(actual.Preparation.Document);
        Assert.Equal(expected.EntityCount, actual.EntityCount);
        Assert.Equal(expected.SpriteCount, actual.SpriteCount);
        Assert.Equal(expected.MeshCount, actual.MeshCount);
        Assert.Equal(expected.Document.Textures.Count, actual.TextureCount);
        Assert.Equal(expected.Warnings, actual.Warnings);
        Assert.Equal(expected.Document.SourceKind, document.SourceKind);
        Assert.Equal(expected.Document.SourceIdentity, document.SourceIdentity);
        Assert.Equal(expected.Document.TriangleCount, actual.Preparation.Triangles);
        Assert.Equal(expected.Document.Meshes.SelectMany(static mesh => mesh.Primitives)
            .SelectMany(static primitive => primitive.Vertices).ToArray(),
            document.Meshes.SelectMany(static mesh => mesh.Primitives).SelectMany(static primitive => primitive.Vertices).ToArray());
        Assert.Equal(expected.Document.Textures[0].PngBytes, document.Textures[0].PngBytes);
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Writes a small existing OMT fixture inside the fixture's verified temporary directory.</summary>
    /// <param name="fixture">The owner responsible for removing its isolated test directory.</param>
    /// <param name="bytes">The existing real-format synthetic container.</param>
    /// <returns>The selected container path.</returns>
    private static string Write(OmtThumbnailFixture fixture, byte[] bytes)
    {
        var path = Path.Combine(fixture.Root, "fixture.omt");
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
