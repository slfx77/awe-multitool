// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks original RT degree words and raw quaternion controls through the production container and track readers.</summary>
public sealed class GrnAnimationDegreeTests
{
    /// <summary>Independent degree words remain inspection data, including unsupported values, without altering raw controls.</summary>
    /// <param name="positionDegree">The exact unsigned header word three.</param>
    /// <param name="orientationDegree">The different unsigned header word four.</param>
    [Theory]
    [InlineData(0u, 2u)]
    [InlineData(2u, 1u)]
    [InlineData(17u, uint.MaxValue)]
    public void ParserPreservesIndependentDegreesAndQuaternionBits(uint positionDegree, uint orientationDegree)
    {
        var bytes = GrnQuadraticRuntimeFixture.Container(2, [0, 1], [Matrix4x4.Identity, Matrix4x4.Identity]);
        // Follow the fixture's section and track offsets rather than assuming the payload's absolute file address.
        var sectionOffset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0x68)));
        var payloadOffset = checked(sectionOffset + (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(sectionOffset + 20)));
        var payload = bytes.AsSpan(payloadOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[(3 * sizeof(uint))..], positionDegree);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[(4 * sizeof(uint))..], orientationDegree);
        const int keyCount = 2;
        const int headerBytes = 13 * sizeof(uint);
        const int timeBytes = 3 * keyCount * sizeof(float);
        const int positionBytes = keyCount * 3 * sizeof(float);
        const int orientationOffset = headerBytes + timeBytes + positionBytes;
        float[] quaternionComponents = [2, -3, -0f, 4, -4, 6, 0, -8];
        for (var component = 0; component < quaternionComponents.Length; component++)
            BinaryPrimitives.WriteSingleLittleEndian(payload[(orientationOffset + component * sizeof(float))..],
                quaternionComponents[component]);

        var source = GrannyFile.Parse(bytes, "rt-degrees.grn");
        var clip = Assert.IsType<GrnClip>(GrnAnimation.Decode(source, "rt-degrees"));
        var track = Assert.Single(clip.Tracks);
        Assert.Equal(positionDegree, track.PositionDegree);
        Assert.Equal(orientationDegree, track.OrientationDegree);
        Assert.Equal(2u, track.ScaleShearDegree);
        Assert.Equal(new float[] { 0, 1 }, track.PositionTimes);
        Assert.Equal(new float[] { 0, 1 }, track.OrientationTimes);
        Assert.Equal(new[] { Vector3.Zero, Vector3.Zero }, track.Positions);
        Assert.Equal(keyCount, track.Orientations.Count);
        for (var key = 0; key < keyCount; key++)
        {
            var quaternion = track.Orientations[key];
            float[] actual = [quaternion.X, quaternion.Y, quaternion.Z, quaternion.W];
            for (var component = 0; component < actual.Length; component++)
                Assert.Equal(BitConverter.SingleToInt32Bits(quaternionComponents[key * 4 + component]),
                    BitConverter.SingleToInt32Bits(actual[component]));
        }

        Assert.Equal(29, track.Orientations[0].LengthSquared());
        Assert.Equal(116, track.Orientations[1].LengthSquared());
        Assert.Equal(-58, Quaternion.Dot(track.Orientations[0], track.Orientations[1]));
    }
}
