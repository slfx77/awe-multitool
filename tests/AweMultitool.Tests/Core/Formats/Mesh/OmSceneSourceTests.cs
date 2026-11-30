using System.Buffers.Binary;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks bounded scene reads, retained occurrence ownership and the real thumbnail preparation path.</summary>
public sealed class OmSceneSourceTests
{
    /// <summary>Retained scene and prop reads preserve all normalized geometry, material, image and collision data.</summary>
    /// <param name="includeCollision">Whether unresolved and absent materials retain their original collision policy.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StreamAndSpanScenesPreserveCompleteDocuments(bool includeCollision)
    {
        using var artwork = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(artwork.Payload);
        var path = WriteContainer(artwork.Root, bytes);
        var token = TestContext.Current.CancellationToken;
        using var source = OmSceneSource.Open(path, cancellationToken: token);

        var expected = OmSceneBuilder.BuildScene(bytes, "scene", includeCollision, path);
        var actual = OmSceneBuilder.BuildScene(source, "scene", includeCollision, path, token);

        AssertDocumentsEqual(expected, actual);
        using var borrowed = OmSceneSource.Borrow(path, bytes.Length, source.Entries,
            (entry, cancellationToken) => source.OpenRead(entry, cancellationToken), token);
        AssertDocumentsEqual(expected, OmSceneBuilder.BuildScene(borrowed, "scene", includeCollision, path, token));
        Assert.Equal(includeCollision ? 4 : 2, actual.TriangleCount);
        Assert.Single(actual.Textures);
        Assert.Equal(Path.GetFullPath(path), source.Path);
        Assert.Equal(bytes.Length, source.Length);
        Assert.Equal(6, source.Entries.Count);
        foreach (var selected in source.Entries.Where(static entry => entry.Directory == OmtFile.ShapeType))
        {
            var spanEntry = OmtFile.GetFileList(bytes).Single(entry =>
                entry.Directory == selected.Directory && entry.Id == selected.Id);
            var expectedShape = OmSceneBuilder.BuildShape(bytes, spanEntry, "selected", includeCollision, path);
            var actualShape = OmSceneBuilder.BuildShape(source, selected, "selected", includeCollision, path, token);
            AssertDocumentsEqual(expectedShape, actualShape);
        }
    }

    /// <summary>Independent admitted cursors retain the opened object across replacement and delay asynchronous retirement.</summary>
    [Fact]
    public async Task PathReplacementAndRetirementPreserveAdmittedLeafBytes()
    {
        using var directory = new ModelExportTestDirectory();
        var bytes = OmtNativePreviewAdmissionTests.Container([]);
        var path = WriteContainer(directory.Root, bytes);
        await using var source = OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken);
        var first = source.Entries.First(static entry => entry.Directory == OmtFile.ShapeType);
        using var left = source.OpenRead(first, TestContext.Current.CancellationToken);
        using var right = source.OpenRead(first, TestContext.Current.CancellationToken);
        Assert.Equal(0, left.Position);
        Assert.Equal(0, right.Position);
        Assert.Equal(first.Size, left.Length);
        Assert.Equal(bytes[(int)first.Offset], left.ReadByte());
        Assert.Equal(0, right.Position);

        var moved = path + ".old";
        File.Move(path, moved);
        var replacement = (byte[])bytes.Clone();
        replacement[(int)first.Offset] = 0;
        await File.WriteAllBytesAsync(path, replacement, TestContext.Current.CancellationToken);
        using (var afterReplacement = source.OpenRead(first, TestContext.Current.CancellationToken))
            Assert.Equal(bytes[(int)first.Offset], afterReplacement.ReadByte());

        var retirement = source.DisposeAsync();
        Assert.False(retirement.IsCompleted);
        Assert.Throws<ObjectDisposedException>(() => source.OpenRead(first, TestContext.Current.CancellationToken));
        left.Position = 0;
        Assert.Equal(bytes.AsSpan((int)first.Offset, (int)first.Size).ToArray(), ReadLeaf(left));
        Assert.Equal(bytes.AsSpan((int)first.Offset, (int)first.Size).ToArray(), ReadLeaf(right));
        await left.DisposeAsync();
        Assert.False(retirement.IsCompleted);
        await right.DisposeAsync();
        await retirement;
        using var exclusive = File.Open(moved, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(bytes.Length, exclusive.Length);
    }

    /// <summary>Matching metadata from another directory or an invented entry cannot impersonate an owned occurrence.</summary>
    [Fact]
    public void ForeignEntriesAreRejectedWithoutPoisoningOwnedReads()
    {
        using var directory = new ModelExportTestDirectory();
        var path = WriteContainer(directory.Root, OmtNativePreviewAdmissionTests.Container([]));
        using var source = OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken);
        using var other = OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken);
        var entry = source.Entries[0];
        var invented = new ArchiveEntry
        {
            Name = entry.Name,
            Directory = entry.Directory,
            Offset = entry.Offset,
            Size = entry.Size,
            Id = entry.Id
        };

        Assert.Throws<ArgumentException>(() => source.OpenRead(other.Entries[0], TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => source.OpenRead(invented, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => OmSceneBuilder.BuildShape(source, invented, "foreign", cancellationToken: TestContext.Current.CancellationToken));
        using var owned = source.OpenRead(entry, TestContext.Current.CancellationToken);
        Assert.Equal("3DSP"u8.ToArray(), ReadPrefix(owned, 4));
    }

    /// <summary>Cancellation precedes missing-file access, aborts parsing through an admitted cursor and leaves the source reusable.</summary>
    [Fact]
    public void CancellationPreservesTokenAndSourceAvailability()
    {
        using var directory = new ModelExportTestDirectory();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var token = canceled.Token;
        Assert.Equal(token, Assert.ThrowsAny<OperationCanceledException>(() => OmSceneSource.Open(
            Path.Combine(directory.Root, "missing.omt"), cancellationToken: token)).CancellationToken);
        var path = WriteContainer(directory.Root, OmtNativePreviewAdmissionTests.Container([]));
        using (var source = OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.Equal(token, Assert.ThrowsAny<OperationCanceledException>(() =>
                source.OpenRead(source.Entries[0], token)).CancellationToken);
            Assert.Equal(token, Assert.ThrowsAny<OperationCanceledException>(() =>
                OmSceneBuilder.BuildScene(source, "canceled", cancellationToken: token)).CancellationToken);
            using var during = new CancellationTokenSource();
            using var leaf = source.OpenRead(source.Entries[0], during.Token);
            during.Cancel();
            Assert.Equal(during.Token, Assert.ThrowsAny<OperationCanceledException>(() =>
                OmShapeFile.Parse(leaf, cancellationToken: during.Token)).CancellationToken);
            Assert.Equal(2, OmSceneBuilder.BuildScene(source, "retry", cancellationToken: TestContext.Current.CancellationToken).TriangleCount);
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using (var source = OmSceneSource.Open(path, cancellationToken: lifetime.Token))
        {
            lifetime.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => OmSceneBuilder.BuildScene(source, "retired",
                cancellationToken: TestContext.Current.CancellationToken));
        }
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    /// <summary>Rejected directory and shape parsing release every factory or temporary leaf handle.</summary>
    [Fact]
    public void MalformedDirectoryAndShapeReleaseHandles()
    {
        using var directory = new ModelExportTestDirectory();
        var path = WriteContainer(directory.Root, new byte[7]);
        Assert.Throws<InvalidDataException>(() => OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken));
        using (var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(7, exclusive.Length);

        var bytes = OmtNativePreviewAdmissionTests.Container([]);
        var shape = OmtFile.GetFileList(bytes).First(static entry => entry.Directory == OmtFile.ShapeType);
        bytes[(int)shape.Offset] = 0;
        File.WriteAllBytes(path, bytes);
        using (var source = OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.Throws<InvalidDataException>(() => OmSceneBuilder.BuildScene(source, "broken", cancellationToken: TestContext.Current.CancellationToken));
            var valid = source.Entries.Single(static entry => entry.Directory == OmtFile.ShapeType && entry.Id == 2);
            Assert.Equal(1, OmSceneBuilder.BuildShape(source, valid, "retry", cancellationToken: TestContext.Current.CancellationToken).TriangleCount);
        }
        Assert.Throws<InvalidDataException>(() => LevelAssembler.Build(path,
            new LevelAssemblyOptions { IncludeSky = false }, TestContext.Current.CancellationToken));
        using var released = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(bytes.Length, released.Length);
    }

    /// <summary>A tiny scene in a two-MiB container gap allocates according to referenced chunks, not the file extent.</summary>
    [Fact]
    public void UnreferencedContainerGapDoesNotBecomeAManagedPayload()
    {
        using var directory = new ModelExportTestDirectory();
        var bytes = OmtNativePreviewAdmissionTests.Container([]);
        const int directoryOffset = 2 * 1024 * 1024;
        var path = WriteContainer(directory.Root, bytes, directoryOffset);
        using (var warm = OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken))
            Assert.Equal(2, OmSceneBuilder.BuildScene(warm, "warm", cancellationToken: TestContext.Current.CancellationToken).TriangleCount);

        var before = GC.GetAllocatedBytesForCurrentThread();
        using var source = OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken);
        var document = OmSceneBuilder.BuildScene(source, "bounded", cancellationToken: TestContext.Current.CancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"OMT scene allocation: compactBytes={bytes.Length}, paddedBytes={source.Length}, allocatedBytes={allocated}.");

        Assert.Equal(2, document.TriangleCount);
        Assert.True(source.Length > directoryOffset);
        Assert.True(allocated < directoryOffset / 2,
            $"Scene preparation allocated {allocated} bytes for a tiny scene with a {directoryOffset}-byte unused gap.");
    }

    /// <summary>Actual gallery preparation ignores unread storage while detecting same-size geometry, material and pixel changes.</summary>
    [Fact]
    public void ThumbnailIdentityTracksConsumedLeavesInsteadOfUnreferencedPayload()
    {
        using var artwork = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(artwork.Payload);
        var path = WriteContainer(artwork.Root, bytes, 4096);
        var timestamp = File.GetLastWriteTimeUtc(path);
        var length = new FileInfo(path).Length;
        var original = PrepareThumbnail(path);
        WriteAt(path, 2048, [0x71]);
        File.SetLastWriteTimeUtc(path, timestamp);
        var unused = PrepareThumbnail(path);
        Assert.Equal(original.ContentHash, unused.ContentHash);
        AssertSharedDocumentsEqual(original.Model.SharedScene!, unused.Model.SharedScene!);

        var entries = OmtFile.GetFileList(bytes);
        var selected = entries.Single(static entry => entry.Directory == OmtFile.ShapeType && entry.Id == 1);
        WriteFloatAt(path, selected.Offset + 50, 9);
        File.SetLastWriteTimeUtc(path, timestamp);
        var geometry = PrepareThumbnail(path);
        Assert.NotEqual(unused.ContentHash, geometry.ContentHash);
        Assert.Equal(9, geometry.Model.SharedScene!.Meshes[0].Primitives[0].Vertices[0].Position.X);

        var material = entries.Single(static entry => entry.Directory == OmtFile.MaterialType);
        WriteFloatAt(path, material.Offset + 4, 0.5f);
        File.SetLastWriteTimeUtc(path, timestamp);
        var alpha = PrepareThumbnail(path);
        Assert.NotEqual(geometry.ContentHash, alpha.ContentHash);
        Assert.Equal(0.5f, Assert.Single(alpha.Model.SharedScene!.Materials).BaseColor.W);

        var canvas = entries.Single(static entry => entry.Directory == OmtFile.CanvasType);
        WriteAt(path, canvas.Offset + 42, [0xaa]);
        File.SetLastWriteTimeUtc(path, timestamp);
        var pixels = PrepareThumbnail(path);
        Assert.NotEqual(alpha.ContentHash, pixels.ContentHash);
        Assert.NotEqual(alpha.Model.SharedScene.Images[0].CopyContent(), pixels.Model.SharedScene!.Images[0].CopyContent());
        Assert.Equal(pixels.ContentHash, PrepareThumbnail(path).ContentHash);
        Assert.Equal(length, new FileInfo(path).Length);
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>The Levels prop adapter retains its selected shape, collision options and absent-shape failure.</summary>
    [Fact]
    public void LevelPropPreparationRetainsSelectionAndMissingShapeBehavior()
    {
        using var directory = new ModelExportTestDirectory();
        var bytes = OmtNativePreviewAdmissionTests.Container([]);
        var path = WriteContainer(directory.Root, bytes);
        var token = TestContext.Current.CancellationToken;
        var selected = OmtFile.GetFileList(bytes).Single(static entry => entry.Directory == OmtFile.ShapeType && entry.Id == 3);
        var expected = OmSceneBuilder.BuildShape(bytes, selected, selected.Name, true, Path.GetFullPath(path));
        var actual = LevelPreviewBuilder.Build(path, null, 3, new LevelAssemblyOptions { IncludeCollision = true }, token);
        Assert.Equal(1, actual.MeshCount);
        AssertDocumentsEqual(expected, actual.Document);
        var error = Assert.Throws<InvalidDataException>(() => LevelPreviewBuilder.Build(path, null, 99, new(), token));
        Assert.Equal("OMT shape 99 is absent from fixture.omt.", error.Message);
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>Whole-level entry points reuse a retained source without consuming its ownership or changing normalized output.</summary>
    [Fact]
    public void LevelAssemblyKeepsBorrowedSourceAvailableAndReleasesPathOwnedSource()
    {
        using var directory = new ModelExportTestDirectory();
        var bytes = OmtNativePreviewAdmissionTests.Container([]);
        var path = WriteContainer(directory.Root, bytes);
        var token = TestContext.Current.CancellationToken;
        var options = new LevelAssemblyOptions { IncludeSky = false };
        var expected = OmSceneBuilder.BuildScene(bytes, "fixture", sourceIdentity: Path.GetFullPath(path));
        using (var source = OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken))
        {
            var retained = LevelAssembler.Build(source, null, options, token);
            AssertDocumentsEqual(expected, retained.Document);
            Assert.Empty(retained.Warnings);
            Assert.Null(retained.Scenario);
            Assert.Null(retained.EntityFilePath);
            Assert.Equal(0, retained.EntityCount);
            using var usable = source.OpenRead(source.Entries[0], token);
            Assert.Equal("3DSP"u8.ToArray(), ReadPrefix(usable, 4));
        }
        AssertDocumentsEqual(expected, LevelAssembler.Build(path, options, token).Document);
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>Compares complete rigid OMT scene data and rejects unexpected animation or skin channels on either path.</summary>
    /// <param name="expected">The existing span conversion result.</param>
    /// <param name="actual">The source-retaining stream conversion result.</param>
    private static void AssertDocumentsEqual(LegacyModelDocument expected, LegacyModelDocument actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.SourceKind, actual.SourceKind);
        Assert.Equal(expected.SourceIdentity, actual.SourceIdentity);
        Assert.Equal(expected.AnimationSourceIdentity, actual.AnimationSourceIdentity);
        Assert.Equal(expected.ExtrasJson, actual.ExtrasJson);
        Assert.Equal(expected.RequiresLegacyBindExport, actual.RequiresLegacyBindExport);
        Assert.Equal(expected.NativePreviewLimitations, actual.NativePreviewLimitations);
        Assert.Equal(expected.TriangleCount, actual.TriangleCount);
        Assert.Empty(expected.Diagnostics);
        Assert.Empty(actual.Diagnostics);
        Assert.Null(expected.Animation);
        Assert.Null(actual.Animation);
        Assert.Empty(expected.Skins);
        Assert.Empty(actual.Skins);
        Assert.Empty(expected.SkeletalAnimations);
        Assert.Empty(actual.SkeletalAnimations);
        Assert.Equal(expected.Scenes.Count, actual.Scenes.Count);
        for (var index = 0; index < expected.Scenes.Count; index++)
        {
            Assert.Equal(expected.Scenes[index].Name, actual.Scenes[index].Name);
            Assert.Equal(expected.Scenes[index].RootNodeIndices, actual.Scenes[index].RootNodeIndices);
        }
        Assert.Equal(expected.Nodes.Count, actual.Nodes.Count);
        for (var index = 0; index < expected.Nodes.Count; index++)
            AssertNodesEqual(expected.Nodes[index], actual.Nodes[index]);
        Assert.Equal(expected.Meshes.Count, actual.Meshes.Count);
        for (var index = 0; index < expected.Meshes.Count; index++)
        {
            var expectedMesh = expected.Meshes[index];
            var actualMesh = actual.Meshes[index];
            Assert.Equal(expectedMesh.Name, actualMesh.Name);
            Assert.Equal(expectedMesh.Primitives.Count, actualMesh.Primitives.Count);
            for (var primitive = 0; primitive < expectedMesh.Primitives.Count; primitive++)
                AssertPrimitivesEqual(expectedMesh.Primitives[primitive], actualMesh.Primitives[primitive]);
        }
        Assert.Equal(expected.Materials.Count, actual.Materials.Count);
        for (var index = 0; index < expected.Materials.Count; index++)
            AssertMaterialsEqual(expected.Materials[index], actual.Materials[index]);
        Assert.Equal(expected.Textures.Count, actual.Textures.Count);
        for (var index = 0; index < expected.Textures.Count; index++)
            AssertTexturesEqual(expected.Textures[index], actual.Textures[index]);
    }

    /// <summary>Compares placement identities, transforms, hierarchy and every supported per-node presentation extension.</summary>
    /// <param name="expected">The span-converted node.</param>
    /// <param name="actual">The corresponding retained-source node.</param>
    private static void AssertNodesEqual(ModelNode expected, ModelNode actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.MeshIndex, actual.MeshIndex);
        Assert.Equal(expected.Transform, actual.Transform);
        Assert.Equal(expected.LegacyExportTransform, actual.LegacyExportTransform);
        Assert.Equal(expected.SkinIndex, actual.SkinIndex);
        Assert.Equal(expected.LocalTrs, actual.LocalTrs);
        Assert.Equal(expected.ChildNodeIndices, actual.ChildNodeIndices);
        Assert.Equal(expected.Billboard, actual.Billboard);
        Assert.Equal(expected.Sky, actual.Sky);
        Assert.Equal(expected.Flipbook, actual.Flipbook);
    }

    /// <summary>Compares all rigid geometry attributes, original order, material links and normal-fallback provenance.</summary>
    /// <param name="expected">The span-converted primitive.</param>
    /// <param name="actual">The corresponding retained-source primitive.</param>
    private static void AssertPrimitivesEqual(ModelPrimitive expected, ModelPrimitive actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.MaterialIndex, actual.MaterialIndex);
        Assert.Equal(expected.Vertices, actual.Vertices);
        Assert.Equal(expected.Indices, actual.Indices);
        Assert.Equal(expected.ExtrasJson, actual.ExtrasJson);
        Assert.Equal(expected.TriangleCount, actual.TriangleCount);
        Assert.Null(expected.VertexSkin);
        Assert.Null(actual.VertexSkin);
        Assert.Empty(expected.MorphTargets);
        Assert.Empty(actual.MorphTargets);
    }

    /// <summary>Compares the complete normalized surface policy and companion texture reference.</summary>
    /// <param name="expected">The span-converted material.</param>
    /// <param name="actual">The corresponding retained-source material.</param>
    private static void AssertMaterialsEqual(RenderMaterial expected, RenderMaterial actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.BaseColor, actual.BaseColor);
        Assert.Equal(expected.TextureIndex, actual.TextureIndex);
        Assert.Equal(expected.AlphaMode, actual.AlphaMode);
        Assert.Equal(expected.AlphaCutoff, actual.AlphaCutoff);
        Assert.Equal(expected.DoubleSided, actual.DoubleSided);
        Assert.Equal(expected.RepeatTexture, actual.RepeatTexture);
        Assert.Equal(expected.Unlit, actual.Unlit);
    }

    /// <summary>Compares texture identity, decoded dimensions, alpha behavior and exact encoded pixels for every mip.</summary>
    /// <param name="expected">The span-decoded companion texture.</param>
    /// <param name="actual">The corresponding retained-source texture.</param>
    private static void AssertTexturesEqual(ModelTexture expected, ModelTexture actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.SourceChunkId, actual.SourceChunkId);
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);
        Assert.Equal(expected.HasTransparency, actual.HasTransparency);
        Assert.Equal(expected.HasSoftAlpha, actual.HasSoftAlpha);
        Assert.Equal(expected.PngBytes, actual.PngBytes);
        Assert.Equal(expected.MipLevels.Count, actual.MipLevels.Count);
        for (var index = 0; index < expected.MipLevels.Count; index++)
        {
            var expectedMip = expected.MipLevels[index];
            var actualMip = actual.MipLevels[index];
            Assert.Equal(expectedMip.Width, actualMip.Width);
            Assert.Equal(expectedMip.Height, actualMip.Height);
            Assert.Equal(expectedMip.ByteLength, actualMip.ByteLength);
            Assert.Equal(expectedMip.CopyContent(), actualMip.CopyContent());
        }
    }

    /// <summary>Compares direct rigid presentation, its metadata, and exact PNG bytes after a change to unread storage.</summary>
    /// <param name="expected">The original directly prepared Shared scene.</param>
    /// <param name="actual">The scene prepared after changing an unconsumed container gap.</param>
    private static void AssertSharedDocumentsEqual(ModelDocument expected, ModelDocument actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.SourceFormat, actual.SourceFormat);
        Assert.Equal(expected.SourceIdentity, actual.SourceIdentity);
        Assert.Equal(expected.DefaultSceneIndex, actual.DefaultSceneIndex);
        Assert.Equal(expected.ExtrasJson, actual.ExtrasJson);
        Assert.Equivalent(expected.Units, actual.Units, strict: true);
        Assert.Equivalent(expected.SourceBasis, actual.SourceBasis, strict: true);
        Assert.Equivalent(expected.Scenes, actual.Scenes, strict: true);
        Assert.Equivalent(expected.Nodes, actual.Nodes, strict: true);
        Assert.Equivalent(expected.Meshes, actual.Meshes, strict: true);
        Assert.Equivalent(expected.Materials, actual.Materials, strict: true);
        Assert.Equal(expected.Samplers, actual.Samplers);
        Assert.Equivalent(expected.Diagnostics, actual.Diagnostics, strict: true);
        Assert.Empty(expected.Animations);
        Assert.Empty(actual.Animations);
        Assert.Empty(expected.Skins);
        Assert.Empty(actual.Skins);
        foreach (var primitive in expected.Meshes.Concat(actual.Meshes).SelectMany(static mesh => mesh.Primitives))
        {
            Assert.Null(primitive.SkinInfluences);
            Assert.Empty(primitive.MorphTargets);
        }

        Assert.Equal(expected.Images.Count, actual.Images.Count);
        for (var index = 0; index < expected.Images.Count; index++)
        {
            var left = expected.Images[index];
            var right = actual.Images[index];
            Assert.Equal(left.Name, right.Name);
            Assert.Equal(left.ExtrasJson, right.ExtrasJson);
            Assert.Null(left.Source);
            Assert.Null(right.Source);
            Assert.Equal(left.ByteLength, right.ByteLength);
            Assert.Equal(left.CopyContent(), right.CopyContent());
            Assert.Equal(left.MipLevels.Count, right.MipLevels.Count);
            for (var mip = 0; mip < left.MipLevels.Count; mip++)
            {
                Assert.Equal(left.MipLevels[mip].Width, right.MipLevels[mip].Width);
                Assert.Equal(left.MipLevels[mip].Height, right.MipLevels[mip].Height);
                Assert.Equal(left.MipLevels[mip].ByteLength, right.MipLevels[mip].ByteLength);
                Assert.Equal(left.MipLevels[mip].CopyContent(), right.MipLevels[mip].CopyContent());
            }
        }
    }

    /// <summary>Runs the Models gallery's exact selected-shape preparation, including same-read identity completion.</summary>
    /// <param name="path">The test-owned container path.</param>
    /// <returns>The direct one-triangle Shared scene with its complete fingerprint and no legacy document.</returns>
    private static ModelThumbnailPreparation PrepareThumbnail(string path)
    {
        var result = ModelPreviewBuilder.PrepareThumbnail(new(ModelSource.Shape, path, "selected", ChunkId: 1),
            Path.GetDirectoryName(path), TestContext.Current.CancellationToken);
        Assert.Equal(32, result.ContentHash?.Length);
        Assert.Null(result.Model.Document);
        var scene = Assert.IsType<ModelDocument>(result.Model.SharedScene);
        Assert.Equal(1, result.Model.Triangles);
        Assert.Equal(1, SceneValidation.CountSceneTriangles(scene, TestContext.Current.CancellationToken));
        return result;
    }

    /// <summary>Writes only real fixture bytes and optionally relocates the directory beyond an unread storage gap.</summary>
    /// <param name="root">The fixture-owned directory.</param>
    /// <param name="bytes">The small authored container, or malformed header.</param>
    /// <param name="directoryOffset">Optional absolute location for the existing directory.</param>
    /// <returns>The test source path.</returns>
    private static string WriteContainer(string root, byte[] bytes, int? directoryOffset = null)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "fixture.omt");
        using var output = File.Create(path);
        if (directoryOffset is not { } relocated)
        {
            output.Write(bytes);
            return path;
        }
        var oldDirectory = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(4));
        Assert.True(relocated >= oldDirectory);
        output.Write(bytes.AsSpan(0, oldDirectory));
        output.Position = 4;
        Span<byte> offset = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(offset, relocated);
        output.Write(offset);
        output.Position = relocated;
        output.Write(bytes.AsSpan(oldDirectory));
        return path;
    }

    /// <summary>Reads the remaining bounded cursor without closing its caller-owned lifetime.</summary>
    /// <param name="source">An admitted retained leaf.</param>
    /// <returns>Exactly the remaining leaf bytes.</returns>
    private static byte[] ReadLeaf(Stream source) => ReadPrefix(source, checked((int)(source.Length - source.Position)));

    /// <summary>Fills one small fixture buffer without depending on whole-file loading.</summary>
    /// <param name="source">The current independent cursor.</param>
    /// <param name="count">The exact requested fixture extent.</param>
    /// <returns>The requested bytes.</returns>
    private static byte[] ReadPrefix(Stream source, int count)
    {
        var bytes = new byte[count];
        source.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Changes one valid big-endian numeric field without replacing unrelated bytes or file metadata.</summary>
    /// <param name="path">The closed fixture source.</param>
    /// <param name="offset">The absolute field position.</param>
    /// <param name="value">The new source-space value.</param>
    private static void WriteFloatAt(string path, long offset, float value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteSingleBigEndian(bytes, value);
        WriteAt(path, offset, bytes);
    }

    /// <summary>Mutates an exact test-owned source range after all previous preparation handles have closed.</summary>
    /// <param name="path">The closed fixture source.</param>
    /// <param name="offset">The absolute start of the small replacement range.</param>
    /// <param name="bytes">The exact replacement bytes.</param>
    private static void WriteAt(string path, long offset, ReadOnlySpan<byte> bytes)
    {
        using var output = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.None);
        output.Position = offset;
        output.Write(bytes);
    }
}
