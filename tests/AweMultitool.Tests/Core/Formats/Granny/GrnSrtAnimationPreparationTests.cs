// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks actual selected-source preparation without changing the existing public animation projection.</summary>
public sealed class GrnSrtAnimationPreparationTests
{
    private static readonly string[] ExpectedJointNames = ["arm", "root", "absent", "unmatched"];
    private static readonly int[] ExpectedJointIndices = [4, 5, 6, 7];

    /// <summary>Both material modes retain bone-order raw sources through exact authored names and preserve legacy channels.</summary>
    /// <param name="inspection">Whether the actual no-pixel inspection preparation is used.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectedExternalSourceRetainsOwnedBindingsAndLegacyFingerprint(bool inspection)
    {
        var (modelBytes, animationBytes) = Pair();
        var originalModel = modelBytes.ToArray();
        var originalAnimation = animationBytes.ToArray();
        var model = GrannyFile.Parse(modelBytes, "model.grn");
        var animation = GrannyFile.Parse(animationBytes, "external-idle.grn");
        var prepared = Prepare(model, animation, inspection, TestContext.Current.CancellationToken);
        var selected = prepared.Animation;
        var sources = Assert.IsAssignableFrom<IReadOnlyList<SceneGranny1SrtCurve?>>(selected.SrtSources);
        Assert.Empty(selected.SrtLimitations);
        Assert.Equal(4, sources.Count);
        var arm = Assert.IsType<SceneGranny1SrtCurve>(sources[0]);
        var root = Assert.IsType<SceneGranny1SrtCurve>(sources[1]);
        Assert.Null(sources[2]); // The matched "absent" source has no authored channels.
        Assert.Null(sources[3]); // "unmatched" exists only in the target skeleton.
        Assert.Equal(10f, Assert.IsType<SceneGrannyCurve>(arm.Translation).ControlPoints[0]);
        Assert.Equal(20f, Assert.IsType<SceneGrannyCurve>(root.Translation).ControlPoints[0]);
        Assert.Equal("external-idle", selected.SrtClipName);
        Assert.Equal(2.75f, selected.SrtClipDurationSeconds);
        Assert.Equal("fixture:model:3", prepared.SourceIdentity);
        Assert.Equal("fixture:animation:7", prepared.AnimationSourceIdentity);
        Assert.Equal(ExpectedJointNames, prepared.Skeleton.Skin.JointNames);
        Assert.Equal(ExpectedJointIndices, prepared.Skeleton.Skin.JointNodeIndices);
        Assert.Contains(0, prepared.Skeleton.Nodes[5].ChildNodeIndices);
        var rawBind = Assert.IsAssignableFrom<IReadOnlyList<GrnRawBindFrame>>(prepared.Skeleton.RawBindFrames)[0];
        Assert.Equal(rawBind.Position, arm.BindFrame.Translation);
        Assert.Equal(rawBind.Orientation, arm.BindFrame.Rotation);
        Assert.Equal(Matrix4x4.Transpose(rawBind.ScaleShear), arm.BindFrame.ScaleShear);
        Assert.NotEqual(prepared.Skeleton.Rest[0].Rotation, arm.BindFrame.Rotation);

        var clip = Assert.IsType<GrnClip>(GrnAnimation.Decode(animation, "external-idle"));
        var mapping = GrnExternalAnimationBinding.Resolve(model, animation, clip);
        Assert.Equal(new[] { 0, 3, 1, -1 }, mapping);
        var baseline = GrnModelBuilder.PrepareAnimation(prepared.Skeleton.Rest, clip, mapping, false,
            prepared.Skeleton.Skin.JointNodeIndices, TestContext.Current.CancellationToken);
        var legacyFingerprint = LegacyFingerprint(baseline.Animation);
        Assert.Equal(legacyFingerprint, LegacyFingerprint(selected.Animation));
        Assert.Equal(baseline.Limitations, selected.Limitations);
        Assert.Equal(originalModel, modelBytes);
        Assert.Equal(originalAnimation, animationBytes);

        var pose = arm.Sample(.25, TestContext.Current.CancellationToken);
        modelBytes.AsSpan().Clear();
        animationBytes.AsSpan().Clear();
        Assert.Equal(pose, arm.Sample(.25, TestContext.Current.CancellationToken));
        Assert.Equal(legacyFingerprint, LegacyFingerprint(selected.Animation));
        var immutable = Assert.IsAssignableFrom<IList<SceneGranny1SrtCurve?>>(sources);
        Assert.True(immutable.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => immutable[0] = null);
        Assert.Same(sources, (selected with { }).SrtSources);
        if (!inspection)
        {
            var legacy = prepared.ToLegacyDocument(TestContext.Current.CancellationToken);
            Assert.Equal(legacyFingerprint, LegacyFingerprint(Assert.Single(legacy.SkeletalAnimations)));
        }
    }

    /// <summary>Expected raw-source refusal is explicit without removing an existing usable legacy animation or its diagnostics.</summary>
    [Fact]
    public void RawRefusalRemainsSeparateFromLegacyChannels()
    {
        var (modelBytes, animationBytes) = Pair(armCurveType: 0);
        var model = GrannyFile.Parse(modelBytes, "model.grn");
        var animation = GrannyFile.Parse(animationBytes, "external-idle.grn");
        var prepared = Prepare(model, animation, false, TestContext.Current.CancellationToken);
        Assert.Null(prepared.Animation.SrtSources);
        var limitation = Assert.Single(prepared.Animation.SrtLimitations);
        Assert.Contains("target bone 0, source track 0", limitation, StringComparison.Ordinal);
        Assert.Contains("factory type 0", limitation, StringComparison.Ordinal);
        var clip = Assert.IsType<GrnClip>(GrnAnimation.Decode(animation, "external-idle"));
        var baseline = GrnModelBuilder.PrepareAnimation(prepared.Skeleton.Rest, clip,
            GrnExternalAnimationBinding.Resolve(model, animation, clip), false,
            prepared.Skeleton.Skin.JointNodeIndices, TestContext.Current.CancellationToken);
        Assert.Equal(LegacyFingerprint(baseline.Animation),
            LegacyFingerprint(prepared.Animation.Animation));
        Assert.Equal(baseline.Limitations, prepared.Animation.Limitations);
        Assert.NotEmpty(prepared.ToLegacyDocument(TestContext.Current.CancellationToken).SkeletalAnimations);
    }

    /// <summary>A selected all-absent clip remains distinct from absent selection or refused raw preparation.</summary>
    [Fact]
    public void SelectedEmptyClipRetainsIdentityAndAbsentMarkers()
    {
        var (modelBytes, animationBytes) = Pair(allAbsent: true);
        var prepared = Prepare(GrannyFile.Parse(modelBytes, "model.grn"),
            GrannyFile.Parse(animationBytes, "empty.grn"), true, TestContext.Current.CancellationToken);
        var sources = Assert.IsAssignableFrom<IReadOnlyList<SceneGranny1SrtCurve?>>(prepared.Animation.SrtSources);
        Assert.Equal(4, sources.Count);
        Assert.All(sources, source => Assert.Null(source));
        Assert.Empty(prepared.Animation.SrtLimitations);
        Assert.Null(prepared.Animation.Animation);
        Assert.Equal("empty", prepared.Animation.SrtClipName);
        Assert.Equal(0f, prepared.Animation.SrtClipDurationSeconds);
    }

    /// <summary>Existing authored-parent validation runs before raw sources can authorize a mismatched target hierarchy.</summary>
    /// <param name="inspection">Whether the actual inspection preparation is used.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MismatchedAuthoredParentRejectsSelectedSource(bool inspection)
    {
        var (modelBytes, animationBytes) = Pair(incompatibleParent: true);
        var model = GrannyFile.Parse(modelBytes, "model.grn");
        var animation = GrannyFile.Parse(animationBytes, "external-idle.grn");
        Assert.Throws<InvalidDataException>(() => Prepare(model, animation, inspection, TestContext.Current.CancellationToken));
    }

    /// <summary>Self-animation keeps its source-local matching and legacy policy without claiming default external SRT semantics.</summary>
    [Fact]
    public void SelfAnimationDoesNotAcquireExternalSrtPayload()
    {
        var (_, bytes) = Pair();
        var source = GrannyFile.Parse(bytes, "self.grn");
        var prepared = Assert.IsType<GrnPreparedModel>(GrnModelBuilder.PrepareModel(source, "self", animate: true,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.NotNull(prepared.Animation.Animation);
        Assert.Null(prepared.Animation.SrtSources);
        Assert.Empty(prepared.Animation.SrtLimitations);
        Assert.Null(prepared.Animation.SrtClipName);
        Assert.Null(prepared.Animation.SrtClipDurationSeconds);
        var clip = Assert.IsType<GrnClip>(GrnAnimation.Decode(source, "self"));
        var identity = Assert.IsType<GrnSkeletonIdentityMap>(GrnSkeletonIdentityMap.Read(source.Body!, 4));
        var baseline = GrnModelBuilder.PrepareAnimation(prepared.Skeleton.Rest, clip, identity.MatchTracks(clip), true,
            prepared.Skeleton.Skin.JointNodeIndices, TestContext.Current.CancellationToken);
        Assert.Equal(LegacyFingerprint(baseline.Animation),
            LegacyFingerprint(prepared.Animation.Animation));
    }

    /// <summary>Cancellation escapes preparation rather than becoming an admission limitation or a partial result.</summary>
    /// <param name="inspection">Whether the actual inspection preparation is used.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellationPreservesBothBorrowedSources(bool inspection)
    {
        var (modelBytes, animationBytes) = Pair();
        var expectedModel = modelBytes.ToArray();
        var expectedAnimation = animationBytes.ToArray();
        var model = GrannyFile.Parse(modelBytes, "model.grn");
        var animation = GrannyFile.Parse(animationBytes, "external-idle.grn");
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => Prepare(model, animation, inspection, canceled.Token));
        Assert.Equal(expectedModel, modelBytes);
        Assert.Equal(expectedAnimation, animationBytes);
    }

    /// <summary>Uses the two real preparation entry points with explicit source occurrences.</summary>
    /// <param name="model">Borrowed parsed target model.</param><param name="animation">Borrowed selected external source.</param>
    /// <param name="inspection">Whether material preparation retains encoded inspection data.</param>
    /// <param name="token">The test or deliberately canceled token.</param>
    /// <returns>The actual owned preparation.</returns>
    private static GrnPreparedModel Prepare(GrannyFile model, GrannyFile animation, bool inspection, CancellationToken token) =>
        Assert.IsType<GrnPreparedModel>(inspection
            ? GrnModelBuilder.InspectModel(model, "model", sourceIdentity: "fixture:model:3", animation: animation,
                animationSourceIdentity: "fixture:animation:7", cancellationToken: token)
            : GrnModelBuilder.PrepareModel(model, "model", sourceIdentity: "fixture:model:3", animation: animation,
                animationSourceIdentity: "fixture:animation:7", cancellationToken: token));

    /// <summary>Creates permuted complete source forests with matched absent, unmatched target and source-only helper bones.</summary>
    /// <param name="armCurveType">A source factory identifier used to exercise raw-only refusal.</param>
    /// <param name="incompatibleParent">Whether the source arm incorrectly names the helper as its parent.</param>
    /// <param name="allAbsent">Whether every source track has no authored channels.</param>
    /// <returns>Independent real-layout parser containers.</returns>
    internal static (byte[] Model, byte[] Animation) Pair(uint armCurveType = 1, bool incompatibleParent = false,
        bool allAbsent = false)
    {
        var model = File("model.grn", ["unmatched", "arm", "root", "absent"], [2, 3, 4, 1], [1, 1, 1, 1], []);
        var animation = File("external-idle.grn", ["absent", "root", "helper", "arm"], [3, 4, 1, 2],
            [3, incompatibleParent ? 0u : 3u, 3, 3],
            [Track(4, 10, armCurveType, allAbsent), Track(1, 0, absent: true),
                Track(3, 999, absent: allAbsent), Track(2, 20, absent: allAbsent)]);
        return (GrannyModelSourceFixture.Encode(model), GrannyModelSourceFixture.Encode(animation));
    }

    /// <summary>Adds independent identity tables and raw binds to the existing skinned triangle fixture.</summary>
    /// <param name="name">Source filename.</param><param name="names">Names in metadata/object order.</param>
    /// <param name="boneIds">Object references in bone order.</param><param name="parents">Original parent words in bone order.</param>
    /// <param name="tracks">Original 1204 records in independently permuted track order.</param>
    /// <returns>A complete semantic file ready for binary encoding and real parsing.</returns>
    private static GrannyFile File(string name, string[] names, uint[] boneIds, uint[] parents, GrannyRecord[] tracks)
    {
        var bones = parents.Select(GrnModelBuilderTests.BonePayload).ToArray();
        for (var index = 0; index < bones.Length; index++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bones[index].AsSpan(4), (name == "model.grn" ? 11 : 511) + index);
            BinaryPrimitives.WriteSingleLittleEndian(bones[index].AsSpan(24), .25f);
            BinaryPrimitives.WriteSingleLittleEndian(bones[index].AsSpan(28), .75f);
            BinaryPrimitives.WriteSingleLittleEndian(bones[index].AsSpan(36), .25f);
            BinaryPrimitives.WriteSingleLittleEndian(bones[index].AsSpan(44), -.125f);
        }
        var records = GrnModelBuilderTests.BoneModel(bones).Body!.Records.ToList();
        var text = Encoding.ASCII.GetBytes("__ObjectName\0" + string.Join('\0', names) + "\0");
        records.AddRange([Record(0x0200, Words((uint)names.Length + 1, (uint)text.Length).Concat(text).ToArray()),
            Record(0x0507, descendants: 1), Record(0x0505), Record(0x0c08, Words(1)), Record(0x0c02, Words(boneIds)),
            Record(0x0b01, descendants: names.Length * 2)]);
        for (var index = 0; index < names.Length; index++)
            records.AddRange([Record(0x0b00, descendants: 1), Record(0x0f04, Words((uint)index + 1))]);
        records.Add(Record(0x0f03, descendants: names.Length * 3));
        for (var index = 0; index < names.Length; index++)
            records.AddRange([Record(0x0f00, descendants: 2), Record(0x0f01, Words(0), 1), Record(0x0f02, Words(0, (uint)index + 1))]);
        records.AddRange(tracks);
        return new GrannyFile { Name = name, Sections = [new GrannySection { Tag = GrannyFile.BodySectionTag, Records = records }] };
    }

    /// <summary>Encodes independent linear domains and nonunit raw rotations, or a completely absent source channel tuple.</summary>
    /// <param name="objectId">The source-local track object reference.</param><param name="tag">A distinguishing position value.</param>
    /// <param name="curveType">The authored factory identifier.</param><param name="absent">Whether all source control counts are zero.</param>
    /// <returns>An owned 1204 record decoded by the actual animation reader.</returns>
    private static GrannyRecord Track(uint objectId, float tag, uint curveType = 1, bool absent = false)
    {
        var count = absent ? 0u : 2u;
        var bytes = new byte[checked((int)GrnAnimation.TrackPayloadLength(count, count, count))];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, objectId);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), curveType);
        for (var word = 3; word < 6; word++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(word * 4), 1);
        for (var word = 6; word < 9; word++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(word * 4), count);
        if (!absent)
        {
            float[] values =
            [
                0, .75f, .25f, 1.5f, .5f, 2.75f,
                tag, 2, 3, tag + 1, 3, 4,
                -.5f, 0, 0, .5f, .5f, 0, 0, -.5f,
                1, .25f, 0, -.125f, 2, 0, 0, 0, 3,
                1, 0, 0, 0, 1, 0, 0, 0, 1
            ];
            for (var index = 0; index < values.Length; index++)
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(52 + index * 4), values[index]);
        }
        return Record(0x1204, bytes);
    }

    /// <summary>Creates a real Granny tag with its unchanged payload and subtree extent.</summary>
    /// <param name="code">The low source tag code.</param><param name="payload">Owned bytes, or empty.</param>
    /// <param name="descendants">Number of following records in this node's subtree.</param><returns>The source record.</returns>
    private static GrannyRecord Record(uint code, byte[]? payload = null, int descendants = 0) =>
        new() { Tag = 0xca5e0000 | code, Payload = payload ?? [], DescendantCount = descendants };

    /// <summary>Encodes source references without depending on host endianness.</summary>
    /// <param name="values">Original source words.</param><returns>Owned little-endian bytes.</returns>
    private static byte[] Words(params uint[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (var index = 0; index < values.Length; index++)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(index * 4), values[index]);
        return bytes;
    }

    /// <summary>Captures every public legacy channel field explicitly, retaining Float32 bits without reflection serialization.</summary>
    /// <param name="animation">The existing public animation projection, or its explicit absence.</param>
    /// <returns>Deterministic typed bytes for exact compatibility comparisons.</returns>
    private static byte[] LegacyFingerprint(ModelSkeletalAnimation? animation)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(animation is not null);
        if (animation is null) return stream.ToArray();
        writer.Write(animation.Name);
        writer.Write(animation.Duration);
        writer.Write(animation.Tracks.Count);
        foreach (var track in animation.Tracks)
        {
            writer.Write(track.NodeIndex);
            WriteTimes(writer, track.Times);
            WriteVectors(writer, track.Translations);
            writer.Write(track.Rotations?.Count ?? -1);
            if (track.Rotations is { } rotations)
                foreach (var rotation in rotations)
                {
                    writer.Write(rotation.X); writer.Write(rotation.Y); writer.Write(rotation.Z); writer.Write(rotation.W);
                }
            WriteVectors(writer, track.Scales);
        }
        writer.Write(animation.MatrixTracks.Count);
        foreach (var track in animation.MatrixTracks)
        {
            writer.Write(track.NodeIndex);
            writer.Write((int)track.Interpolation);
            writer.Write(track.CurveDurationSeconds);
            WriteTimes(writer, track.Times);
            writer.Write(track.Matrices.Count);
            foreach (var matrix in track.Matrices) WriteMatrix(writer, matrix);
        }
        writer.Write(animation.TransformBases.Count);
        foreach (var basis in animation.TransformBases)
        {
            writer.Write(basis.NodeIndex);
            WriteMatrix(writer, basis.PostTransform);
        }
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>Writes a complete ordered knot domain using its original Float32 representations.</summary>
    /// <param name="writer">The owned compatibility snapshot sink.</param><param name="times">The original source knots.</param>
    private static void WriteTimes(BinaryWriter writer, IReadOnlyList<float> times)
    {
        writer.Write(times.Count);
        foreach (var time in times) writer.Write(time);
    }

    /// <summary>Distinguishes absent vector channels from empty ones and retains every component bit.</summary>
    /// <param name="writer">The owned compatibility snapshot sink.</param><param name="values">Original vectors, or null.</param>
    private static void WriteVectors(BinaryWriter writer, IReadOnlyList<Vector3>? values)
    {
        writer.Write(values?.Count ?? -1);
        if (values is null) return;
        foreach (var value in values)
        {
            writer.Write(value.X); writer.Write(value.Y); writer.Write(value.Z);
        }
    }

    /// <summary>Writes all affine matrix fields, including structural border values, without numeric reformatting.</summary>
    /// <param name="writer">The owned compatibility snapshot sink.</param><param name="matrix">The original matrix.</param>
    private static void WriteMatrix(BinaryWriter writer, Matrix4x4 matrix)
    {
        ReadOnlySpan<float> values =
        [
            matrix.M11, matrix.M12, matrix.M13, matrix.M14, matrix.M21, matrix.M22, matrix.M23, matrix.M24,
            matrix.M31, matrix.M32, matrix.M33, matrix.M34, matrix.M41, matrix.M42, matrix.M43, matrix.M44
        ];
        foreach (var value in values) writer.Write(value);
    }
}
