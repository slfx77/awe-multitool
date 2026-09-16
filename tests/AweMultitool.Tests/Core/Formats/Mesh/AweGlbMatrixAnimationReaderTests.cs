using System.Buffers.Binary;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks legacy identity and raw-accessor semantics independently of the retained browser.</summary>
public sealed class AweGlbMatrixAnimationReaderTests
{
    /// <summary>Strided matrices retain complete values, repeated knots, declared duration, and existing standard channels.</summary>
    [Theory]
    [InlineData("LINEAR", SceneMatrixInterpolation.LinearExtrapolatedEnd)]
    [InlineData("STEP_NEXT", SceneMatrixInterpolation.NextKey)]
    public void PaddedAccessorsPreserveEveryAuthoredKey(string mode, SceneMatrixInterpolation expected)
    {
        var fixture = new AweGlbMatrixFixture();
        fixture.Track["interpolation"] = mode;
        var imported = AweGlbMatrixFixture.Imported();
        using var json = JsonDocument.Parse(fixture.Root.ToJsonString());
        var clips = AweGlbMatrixAnimationReader.Read(imported, json.RootElement, fixture.Glb(), TestContext.Current.CancellationToken);
        var clip = Assert.Single(clips);
        var track = Assert.Single(clip.MatrixTracks);
        Assert.Same(imported.Animations[0].TransformTracks[0], clip.TransformTracks[0]);
        Assert.Equal(1f, Assert.IsType<float>(clip.DurationSeconds));
        Assert.Equal(1, track.NodeIndex);
        Assert.Equal(expected, track.Interpolation);
        Assert.Equal(AweGlbMatrixFixture.Times, track.Times);
        Assert.Equal(AweGlbMatrixFixture.Matrices, track.Matrices);
        SceneValidation.Validate(new SceneDocument(imported.SourceFormat, imported.Name, imported.Scenes,
            imported.Nodes, imported.Meshes, animations: clips), TestContext.Current.CancellationToken);
    }

    /// <summary>Matrix-only clips append after the standard animation domain without reindexing it.</summary>
    [Fact]
    public void MatrixOnlyClipAppendsWithoutChangingStandardIdentity()
    {
        var fixture = new AweGlbMatrixFixture();
        fixture.Clip.Remove("animation");
        fixture.Clip["name"] = "matrix-only";
        var imported = AweGlbMatrixFixture.Imported();
        var clips = Read(fixture, imported);
        Assert.Equal(2, clips.Count);
        Assert.Same(imported.Animations[0], clips[0]);
        Assert.Equal("matrix-only", clips[1].Name);
        Assert.Single(clips[1].MatrixTracks);
    }

    /// <summary>No recognized sidecar leaves the existing shared animation collection untouched.</summary>
    [Fact]
    public void MissingProtocolReturnsOriginalCollection()
    {
        var imported = AweGlbMatrixFixture.Imported();
        using var json = JsonDocument.Parse("{}");
        Assert.Same(imported.Animations, AweGlbMatrixAnimationReader.Read(imported, json.RootElement, ReadOnlyMemory<byte>.Empty,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Source indices, clip names, and interpolation cannot be silently repaired or rebound.</summary>
    [Theory]
    [InlineData("clip-name")]
    [InlineData("clip-index")]
    [InlineData("matrix-only-collision")]
    [InlineData("duplicate-target")]
    [InlineData("target-range")]
    [InlineData("trs-conflict")]
    [InlineData("interpolation")]
    [InlineData("duration")]
    public void ContradictoryMetadataIsRejected(string defect)
    {
        var fixture = new AweGlbMatrixFixture();
        switch (defect)
        {
            case "clip-name": fixture.Clip["name"] = "wrong"; break;
            case "clip-index": fixture.Clip["animation"] = 1; break;
            case "matrix-only-collision": fixture.Clip.Remove("animation"); break;
            case "duplicate-target": fixture.Clip["tracks"]!.AsArray().Add(fixture.Track.DeepClone()); break;
            case "target-range": fixture.Track["node"] = 2; break;
            case "trs-conflict": fixture.Track["node"] = 0; break;
            case "interpolation": fixture.Track["interpolation"] = "LINEAR_DECOMPOSED"; break;
            case "duration": fixture.Clip["duration"] = -1; break;
        }
        Assert.Throws<InvalidDataException>(() => Read(fixture));
    }

    /// <summary>Invalid byte layouts and nonfinite or non-affine payloads fail before a restored clip is returned.</summary>
    [Theory]
    [InlineData("count")]
    [InlineData("stride")]
    [InlineData("range")]
    [InlineData("component")]
    [InlineData("time")]
    [InlineData("matrix")]
    [InlineData("affine")]
    public void InvalidAccessorsAreRejected(string defect)
    {
        var fixture = new AweGlbMatrixFixture();
        switch (defect)
        {
            case "count": fixture.Root["accessors"]![1]!["count"] = 3; break;
            case "stride": fixture.Root["bufferViews"]![1]!["byteStride"] = 60; break;
            case "range": fixture.Root["accessors"]![1]!["byteOffset"] = 100; break;
            case "component": fixture.Root["accessors"]![1]!["componentType"] = 5123; break;
            case "time": BinaryPrimitives.WriteSingleLittleEndian(fixture.Binary.AsSpan(8), float.NaN); break;
            case "matrix": BinaryPrimitives.WriteSingleLittleEndian(fixture.Binary.AsSpan(AweGlbMatrixFixture.MatrixStart), float.PositiveInfinity); break;
            case "affine": BinaryPrimitives.WriteSingleLittleEndian(fixture.Binary.AsSpan(AweGlbMatrixFixture.MatrixStart + 60), 0); break;
        }
        Assert.Throws<InvalidDataException>(() => Read(fixture));
    }

    /// <summary>Unsupported revisions or storage forms remain explicit capability failures.</summary>
    [Theory]
    [InlineData("revision")]
    [InlineData("sparse")]
    [InlineData("uri")]
    public void UnsupportedRepresentationsRemainExplicit(string defect)
    {
        var fixture = new AweGlbMatrixFixture();
        switch (defect)
        {
            case "revision": fixture.Root["extras"]!["aweMatrixAnimations"]!["version"] = 99; break;
            case "sparse": fixture.Root["accessors"]![1]!["sparse"] = new System.Text.Json.Nodes.JsonObject(); break;
            case "uri": fixture.Root["buffers"]![0]!["uri"] = "data:application/octet-stream;base64,AA=="; break;
        }
        Assert.Throws<NotSupportedException>(() => Read(fixture));
    }

    /// <summary>Repeated references to the same binary accessor still consume new decoded copies and share one budget.</summary>
    [Fact]
    public void DecodedBudgetIncludesImmutableCopiesAndRepeatedAccessors()
    {
        var fixture = new AweGlbMatrixFixture();
        using var json = JsonDocument.Parse(fixture.Root.ToJsonString());
        var reader = new AweGlbMatrixAccessorReader(json.RootElement, fixture.Glb(), maximumDecodedBytes: 600,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(4, reader.Read(1, 0, 1, SceneMatrixInterpolation.NextKey).Times.Count);
        Assert.Throws<InvalidDataException>(() => reader.Read(1, 0, 1, SceneMatrixInterpolation.NextKey));
    }

    /// <summary>Cancellation precedes metadata traversal and key allocation.</summary>
    [Fact]
    public void CanceledImportCannotReturnAClip()
    {
        var fixture = new AweGlbMatrixFixture();
        using var json = JsonDocument.Parse(fixture.Root.ToJsonString());
        Assert.Throws<OperationCanceledException>(() => AweGlbMatrixAnimationReader.Read(AweGlbMatrixFixture.Imported(),
            json.RootElement, fixture.Glb(), new CancellationToken(true)));
    }

    /// <summary>Invokes the adapter against matching borrowed JSON and binary input.</summary>
    private static IReadOnlyList<SceneAnimation> Read(AweGlbMatrixFixture fixture, SceneDocument? imported = null)
    {
        using var json = JsonDocument.Parse(fixture.Root.ToJsonString());
        return AweGlbMatrixAnimationReader.Read(imported ?? AweGlbMatrixFixture.Imported(), json.RootElement,
            fixture.Glb(), TestContext.Current.CancellationToken);
    }
}
