// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Granny;
using AweMultitool.Tests.Core.Formats.Mesh;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks the registered conversion adapter's compatibility policies and borrowed-owner failure boundaries.</summary>
public sealed class GrannyModelPreparationOperationTests
{
    /// <summary>Conversion and preview reuse parsing while retaining their established animation-admission and provenance policies.</summary>
    [Fact]
    public async Task ConversionRetainsStaticFallbackWithoutWeakeningInteractiveAdmission()
    {
        using var directory = CreateDirectory();
        var model = Path.Combine(directory.Root, "actor.grn");
        await File.WriteAllBytesAsync(model, GrannyModelSourceFixture.Encode(
            GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)])), TestContext.Current.CancellationToken);
        var textures = new GrannyTextureLibrary(directory.Root);

        var converted = Assert.IsType<LegacyModelDocument>(await AweOperations.PrepareGrannyModelAsync(
            new(model, textures, animateOwnAnimation: true), TestContext.Current.CancellationToken));

        Assert.Equal(1, converted.TriangleCount);
        Assert.Empty(converted.SkeletalAnimations);
        Assert.Null(converted.SourceIdentity);
        Assert.Null(converted.AnimationSourceIdentity);
        Assert.Throws<InvalidDataException>(() => GrannyModelLoader.Load(model, textures,
            animateOwnAnimation: true, cancellationToken: TestContext.Current.CancellationToken));
        var preview = Assert.IsType<ModelPreviewPreparation>(GrannyModelLoader.LoadPrepared(model, textures,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(Path.GetFullPath(model), preview.SharedScene!.SourceIdentity);
        Assert.Empty(preview.SharedScene.Animations);
    }

    /// <summary>Texture-output failure propagates before GR2 model publication, preserving prior outputs and releasing file handles.</summary>
    [Fact]
    public async Task TextureObserverFailurePropagatesUnchangedAndReleasesSource()
    {
        using var directory = CreateDirectory();
        var model = Path.Combine(directory.Root, "actor.gr2");
        await File.WriteAllBytesAsync(model, GrannyModelSourceFixture.Encode(
            Gr2BindShearFixture.Create(true, Matrix4x4.Identity, includeEmptyTextures: true)), TestContext.Current.CancellationToken);
        var expected = new IOException("The independent texture destination is unavailable.");
        var calls = 0;
        var request = new GrannyModelPreparationRequest(model, new GrannyTextureLibrary(directory.Root),
            observeTextures: _ => { calls++; throw expected; });

        var actual = await Assert.ThrowsAsync<IOException>(() => AweOperations.PrepareGrannyModelAsync(request,
            TestContext.Current.CancellationToken));

        Assert.Same(expected, actual);
        Assert.Equal(1, calls);
        using var released = new FileStream(model, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(released.Length > 0);
    }

    /// <summary>Cancellation after texture delivery prevents geometry construction and preserves the caller's token.</summary>
    [Fact]
    public async Task CancellationAfterTextureObservationPreventsModelPublication()
    {
        using var directory = CreateDirectory();
        var model = Path.Combine(directory.Root, "actor.gr2");
        await File.WriteAllBytesAsync(model, GrannyModelSourceFixture.Encode(
            Gr2BindShearFixture.Create(true, Matrix4x4.Identity, includeEmptyTextures: true)), TestContext.Current.CancellationToken);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var observed = false;
        var request = new GrannyModelPreparationRequest(model, new GrannyTextureLibrary(directory.Root),
            observeTextures: _ => { observed = true; cancellation.Cancel(); });

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AweOperations.PrepareGrannyModelAsync(request, cancellation.Token));

        Assert.True(observed);
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        using var released = new FileStream(model, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(released.Length > 0);
    }

    /// <summary>Creates fixture storage under the existing validated temporary-directory owner.</summary>
    /// <returns>The owner used to remove only this case's source and output files.</returns>
    private static ModelExportTestDirectory CreateDirectory()
    {
        var owner = new ModelExportTestDirectory();
        Directory.CreateDirectory(owner.Root);
        return owner;
    }
}
