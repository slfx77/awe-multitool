// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Verifies zero-displacement mode-one admission without losing the original local controls or outer placement.</summary>
public sealed class Gr2ZeroRootMotionTests
{
    /// <summary>Qualified zero loops preserve the original local curves and outer frames and declare the prepared controller policy.</summary>
    /// <param name="flags">The original mode-one flag value, retained without masking.</param>
    /// <param name="converted">Whether known null comes from qualified SDK conversion instead of a stored pointer.</param>
    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(1, true)]
    [InlineData(3, true)]
    public void ZeroLoopPreservesLocalCurvesAndIndependentPlacement(int flags, bool converted)
    {
        var motion = new Gr2RootMotionMetadata(Vector3.Zero, null, !converted, null)
        {
            Conversion = converted ? Gr2RootMotionConversion.Granny24010Legacy124Null :
                Gr2RootMotionConversion.Unknown
        };
        var parts = Gr2RetainedRigFixture.Create(accumulationFlags: flags, rootMotion: motion);
        var original = parts.RetainedRigs[0].Clips[1];
        var prepared = Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken);
        var baseline = Gr2NativeSrtRig.Prepare(Gr2RetainedRigFixture.Create(), TestContext.Current.CancellationToken);
        Assert.Same(original.Tracks[0].Curve, Assert.Single(prepared.Animations[0].MatrixTracks).Granny2Srt);
        Assert.Equal(baseline.Nodes.Count, prepared.Nodes.Count);
        for (var node = 0; node < prepared.Nodes.Count; node++)
            Gr2RetainedRigFixture.AssertMatrixBits(baseline.Nodes[node].LocalTransform, prepared.Nodes[node].LocalTransform);
        Assert.Equal(flags, original.Groups[0].AccumulationFlags);
        Assert.Same(motion, original.Groups[0].RootMotion);
        Assert.Equal(!converted, original.Groups[0].RootMotion!.HasRootMotionMember);
        using var metadata = JsonDocument.Parse(prepared.Animations[0].ExtrasJson!);
        Assert.Equal("granny-2.4.0.10-mode1-zero-loop-fixed-placement",
            metadata.RootElement.GetProperty("aweGr2ControllerPolicy").GetString());
        Assert.Equal("single-unit-noncycling", metadata.RootElement.GetProperty("sampling").GetString());
        Assert.DoesNotContain("aweGr2ControllerPolicy", prepared.Animations[1].ExtrasJson!, StringComparison.Ordinal);
    }

    /// <summary>Unknown motion, nonzero or nonfinite components, signed zero and root records never acquire zero-motion authority.</summary>
    /// <param name="variant">The independently unqualified metadata condition.</param>
    [Theory]
    [InlineData("unknown")]
    [InlineData("missing-root-member")]
    [InlineData("periodic")]
    [InlineData("root-track")]
    [InlineData("x")]
    [InlineData("y")]
    [InlineData("z")]
    [InlineData("negative-zero")]
    [InlineData("nan")]
    [InlineData("infinity")]
    public void UnqualifiedMotionStillRefuses(string variant)
    {
        Gr2RootMotionMetadata? motion = new(Vector3.Zero, null, true, null);
        motion = variant switch
        {
            "unknown" => null,
            "missing-root-member" => motion with { HasRootMotionMember = false },
            "periodic" => motion with { PeriodicLoop = new Gr2Address(0, 32) },
            "root-track" => motion with { RootMotion = new Gr2Address(0, 64) },
            "x" => motion with { LoopTranslation = Vector3.UnitX },
            "y" => motion with { LoopTranslation = Vector3.UnitY },
            "z" => motion with { LoopTranslation = Vector3.UnitZ },
            "negative-zero" => motion with { LoopTranslation = new Vector3(BitConverter.Int32BitsToSingle(int.MinValue), 0, 0) },
            "nan" => motion with { LoopTranslation = new Vector3(0, float.NaN, 0) },
            "infinity" => motion with { LoopTranslation = new Vector3(0, 0, float.PositiveInfinity) },
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };
        var parts = Gr2RetainedRigFixture.Create(accumulationFlags: 3, rootMotion: motion);
        var failure = Assert.Throws<NotSupportedException>(() =>
            Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken));
        Assert.Contains("0x00000003 require qualified root-motion handling", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>The conversion marker cannot override source motion fields or an unknown conversion policy.</summary>
    /// <param name="variant">The independently unqualified metadata condition.</param>
    [Theory]
    [InlineData("unknown-conversion")]
    [InlineData("periodic")]
    [InlineData("root-track")]
    [InlineData("nonzero-loop")]
    [InlineData("negative-zero")]
    [InlineData("nonfinite-loop")]
    public void ConvertedNullDoesNotOverrideSourceMotion(string variant)
    {
        var motion = new Gr2RootMotionMetadata(Vector3.Zero, null, false, null)
        {
            Conversion = Gr2RootMotionConversion.Granny24010Legacy124Null
        };
        motion = variant switch
        {
            "unknown-conversion" => motion with { Conversion = (Gr2RootMotionConversion)int.MaxValue },
            "periodic" => motion with { PeriodicLoop = new Gr2Address(0, 32) },
            "root-track" => motion with { RootMotion = new Gr2Address(0, 64) },
            "nonzero-loop" => motion with { LoopTranslation = Vector3.UnitY },
            "negative-zero" => motion with { LoopTranslation = new Vector3(0, 0, BitConverter.Int32BitsToSingle(int.MinValue)) },
            "nonfinite-loop" => motion with { LoopTranslation = new Vector3(float.NaN, 0, 0) },
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };
        Assert.Throws<NotSupportedException>(() => Gr2NativeSrtRig.Prepare(
            Gr2RetainedRigFixture.Create(accumulationFlags: 1, rootMotion: motion), TestContext.Current.CancellationToken));
    }

    /// <summary>Metadata cannot admit an unsupported controller mode or a zero, invalid or unbounded source interval.</summary>
    /// <param name="flags">The complete source controller value.</param>
    /// <param name="duration">The authored interval.</param>
    [Theory]
    [InlineData(4, 1f)]
    [InlineData(5, 1f)]
    [InlineData(7, 1f)]
    [InlineData(int.MinValue, 1f)]
    [InlineData(1, 0f)]
    [InlineData(3, -1f)]
    [InlineData(3, float.NaN)]
    [InlineData(3, float.PositiveInfinity)]
    public void ZeroMetadataDoesNotOverrideOtherAdmissionRules(int flags, float duration)
    {
        var parts = Gr2RetainedRigFixture.Create(accumulationFlags: flags, firstDuration: duration,
            rootMotion: new Gr2RootMotionMetadata(Vector3.Zero, null, true, null));
        Assert.Throws<NotSupportedException>(() => Gr2NativeSrtRig.Prepare(parts, TestContext.Current.CancellationToken));
    }

    /// <summary>Converted null remains limited to the existing mode-one finite positive sampling interval.</summary>
    /// <param name="flags">The complete source controller value.</param>
    /// <param name="duration">The authored interval.</param>
    [Theory]
    [InlineData(5, 1f)]
    [InlineData(1, 0f)]
    [InlineData(1, float.PositiveInfinity)]
    public void ConvertedNullDoesNotOverrideControllerOrInterval(int flags, float duration)
    {
        var motion = new Gr2RootMotionMetadata(Vector3.Zero, null, false, null)
        {
            Conversion = Gr2RootMotionConversion.Granny24010Legacy124Null
        };
        Assert.Throws<NotSupportedException>(() => Gr2NativeSrtRig.Prepare(
            Gr2RetainedRigFixture.Create(accumulationFlags: flags, firstDuration: duration, rootMotion: motion),
            TestContext.Current.CancellationToken));
    }
}
