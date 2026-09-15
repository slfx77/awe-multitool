using Slfx77.Multitool.Core.Models;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks exact affine inverse-bind production without accepting projective source transforms.</summary>
public sealed class Gr2AffineTransformTests
{
    /// <summary>A valid authored inverse remains unchanged under the reader's existing consistency policy.</summary>
    [Fact]
    public void ValidStoredInverseRetainsAuthoredComponents()
    {
        var world = Matrix4x4.CreateTranslation(3, 4, 5);
        var stored = Matrix4x4.CreateTranslation(-3.0001f, -4, -5);
        Assert.True(Gr2ModelBuilder.TryResolveInverseBind(world, stored, out var result));
        Assert.Equal(stored, result);
    }

    /// <summary>A one-ULP homogeneous-column error cannot pass through the permissive inverse-consistency check.</summary>
    [Fact]
    public void RoundedStoredHomogeneousColumnUsesStructuralFallback()
    {
        var world = ShearedReflectedWorld();
        var stored = ExpectedInverse();
        stored.M44 = float.BitIncrement(1);
        Assert.False(SceneAffineTransform.IsFiniteAffine(stored));
        Assert.True(Gr2ModelBuilder.TryResolveInverseBind(world, stored, out var result));
        Assert.Equal(ExpectedInverse(), result);
        Assert.True(SceneAffineTransform.IsFiniteAffine(result));
    }

    /// <summary>The inverse preserves a genuine shear, reflection and translated origin with an exact affine column.</summary>
    [Fact]
    public void StructuralInversePreservesShearReflectionAndTranslation()
    {
        Assert.True(SceneAffineTransform.TryInvert(ShearedReflectedWorld(), out var result));
        Assert.Equal(ExpectedInverse(), result);
        Assert.Equal(new Vector3(-2.5f, 17 / 6f, 1.75f), Vector3.Transform(Vector3.Zero, result));
    }

    /// <summary>Finite inverses do not fail merely because a Float32 determinant would overflow or underflow.</summary>
    /// <param name="scale">An explicit large or small affine unit scale.</param>
    [Theory]
    [InlineData(1e20f)]
    [InlineData(1e-20f)]
    public void StructuralInverseUsesDoubleDeterminantRange(float scale)
    {
        Assert.True(SceneAffineTransform.TryInvert(Matrix4x4.CreateScale(scale), out var result));
        Assert.Equal(Matrix4x4.CreateScale(1 / scale), result);
        Assert.True(SceneAffineTransform.IsFiniteAffine(result));
    }

    /// <summary>An invalid stored candidate is repaired only from a separately valid affine world, never by zeroing its terms.</summary>
    [Fact]
    public void StoredProjectiveCandidateIsRebuiltFromTheActualBind()
    {
        var stored = Matrix4x4.Identity;
        stored.M14 = 0.00001f;
        Assert.False(SceneAffineTransform.TryInvert(stored, out _));
        Assert.True(Gr2ModelBuilder.TryResolveInverseBind(Matrix4x4.Identity, stored, out var result));
        Assert.Equal(Matrix4x4.Identity, result);
    }

    /// <summary>Non-affine, singular and unrepresentable actual bind transforms cannot be hidden by a stored identity.</summary>
    /// <param name="fault">The malformed or noninvertible component domain.</param>
    [Theory]
    [InlineData("projective")]
    [InlineData("homogeneous")]
    [InlineData("singular")]
    [InlineData("nonfinite")]
    [InlineData("inverse-overflow")]
    public void InvalidActualBindCannotBeCanonicalized(string fault)
    {
        var world = Matrix4x4.Identity;
        switch (fault)
        {
            case "projective": world.M14 = float.Epsilon; break;
            case "homogeneous": world.M44 = float.BitIncrement(1); break;
            case "singular": world.M11 = 0; break;
            case "nonfinite": world.M41 = float.PositiveInfinity; break;
            case "inverse-overflow": world.M11 = float.Epsilon; break;
        }
        Assert.False(SceneAffineTransform.TryInvert(world, out var inverse));
        Assert.Equal(default, inverse);
        Assert.False(Gr2ModelBuilder.TryResolveInverseBind(world, Matrix4x4.Identity, out inverse));
        Assert.Equal(default, inverse);
    }

    /// <summary>Constructs a nonsymmetric affine map with independently invertible triangular coefficients.</summary>
    /// <returns>The exact row-vector test transform.</returns>
    private static Matrix4x4 ShearedReflectedWorld() => new(
        2, 1, 0, 0,
        0, 3, 0, 0,
        0, 0, -4, 0,
        5, -6, 7, 1);

    /// <summary>Returns the analytically inverted linear map and negative transformed translation.</summary>
    /// <returns>The independent exact Float32 expectation for the test transform.</returns>
    private static Matrix4x4 ExpectedInverse() => new(
        .5f, -1 / 6f, 0, 0,
        0, 1 / 3f, 0, 0,
        0, 0, -.25f, 0,
        -2.5f, 17 / 6f, 1.75f, 1);
}
