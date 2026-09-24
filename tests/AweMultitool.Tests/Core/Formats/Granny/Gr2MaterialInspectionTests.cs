// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks unresolved material identity, source ownership and cancellation without invoking an image decoder.</summary>
public sealed class Gr2MaterialInspectionTests
{
    /// <summary>Distinct materials with identical names retain separate identities while one exact texture address resolves only once.</summary>
    [Fact]
    public void AddressReusePreservesMaterialsAndGroupedConstituents()
    {
        var texture = Gr2MipTextureFixture.Create(99, 2, 2, [[1, 2], [3]]);
        var first = Encoded("same", [9]);
        var second = Encoded("same", [8, 7]);
        var external = new List<SceneImage> { first, second };
        var calls = 0;
        var inspect = new Gr2MaterialInspection(name =>
        {
            Assert.Equal("authored.tga", name);
            calls++;
            return external;
        }, "fixture:model/occurrence:7", TestContext.Current.CancellationToken);
        inspect.AddMaterial(0, new Gr2Address(2, 16), "same", texture);
        inspect.AddMaterial(1, new Gr2Address(2, 32), "same", texture);
        inspect.CompleteWrap([new RenderMaterial { Name = "same", RepeatTexture = false },
            new RenderMaterial { Name = "same", RepeatTexture = true }]);
        external.Clear();
        Assert.Equal(1, calls);
        Assert.Equal(4, inspect.Images.Count);
        Assert.Same(first, inspect.Images[0]);
        Assert.Same(second, inspect.Images[1]);
        Assert.Equal(new byte[] { 1, 2 }, inspect.Images[2].Source!.Original!.CopyContent());
        Assert.Equal(new byte[] { 3 }, inspect.Images[3].Source!.Original!.CopyContent());
        Assert.All(inspect.Materials, material =>
        {
            Assert.Null(material.Texture);
            Assert.Equal("awt.gr2.material-preparation", material.Source!.RequiredPreparation!.Code);
        });
        using var group = JsonDocument.Parse(inspect.NativeStates[0].PayloadJson);
        Assert.Equal(2, group.RootElement.GetProperty("externalCandidates").GetArrayLength());
        Assert.Equal(2, group.RootElement.GetProperty("embeddedConstituents").GetArrayLength());
        Assert.Equal(2, group.RootElement.GetProperty("embeddedConstituents")[0].GetProperty("imageIndex").GetInt32());
        using var firstMaterial = JsonDocument.Parse(inspect.NativeStates[1].PayloadJson);
        using var secondMaterial = JsonDocument.Parse(inspect.NativeStates[2].PayloadJson);
        Assert.Equal(16, firstMaterial.RootElement.GetProperty("materialAddress").GetProperty("offset").GetInt32());
        Assert.Equal(32, secondMaterial.RootElement.GetProperty("materialAddress").GetProperty("offset").GetInt32());
        Assert.Equal(0, secondMaterial.RootElement.GetProperty("textureGroupOrdinal").GetInt32());
        Assert.False(firstMaterial.RootElement.GetProperty("derivedRepeatTexture").GetBoolean());
        Assert.True(secondMaterial.RootElement.GetProperty("derivedRepeatTexture").GetBoolean());
    }

    /// <summary>Texture references remain unresolved even when every embedded image is missing; untextured factors need no decoder.</summary>
    [Fact]
    public void MissingAndUntexturedMaterialsRemainDistinct()
    {
        var texture = Gr2MipTextureFixture.Create(99, 1, 1, []);
        var inspect = new Gr2MaterialInspection(null, null, TestContext.Current.CancellationToken);
        inspect.AddMaterial(0, new Gr2Address(2, 16), "missing", texture);
        inspect.AddMaterial(1, new Gr2Address(2, 32), "plain", null);
        Assert.NotNull(inspect.Materials[0].Source!.RequiredPreparation);
        Assert.Null(inspect.Materials[1].Source);
        Assert.Equal(Vector4.One, inspect.Materials[1].BaseColor);
        Assert.NotEmpty(inspect.Images);
        Assert.All(inspect.Images, image => Assert.NotNull(image.Source!.MissingReason));
    }

    /// <summary>Cancellation after an external callback stops embedded copies and prevents a completed material from escaping.</summary>
    [Fact]
    public async Task CancellationAfterResolverPreventsFurtherPreparation()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var texture = Gr2MipTextureFixture.Create(99, 1, 1, [[1]]);
        var calls = 0;
        var before = new Gr2MaterialInspection(_ => { calls++; return []; }, null, cancelled.Token);
        Assert.Throws<OperationCanceledException>(() => before.AddMaterial(0, default, "x", texture));
        Assert.Equal(0, calls);
        using var during = new CancellationTokenSource();
        var after = new Gr2MaterialInspection(_ =>
        {
            calls++;
            during.Cancel();
            return [Encoded("external", [4])];
        }, null, during.Token);
        Assert.Throws<OperationCanceledException>(() => after.AddMaterial(0, default, "x", texture));
        Assert.Equal(1, calls);
        Assert.Empty(after.Images);
        Assert.Empty(after.Materials);
    }

    /// <summary>Null and non-source resolver entries fail explicitly before any appearance claim is published.</summary>
    /// <param name="nullList">Whether the invalid value is the result list or its first image.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidResolverResultIsRejected(bool nullList)
    {
        var texture = Gr2MipTextureFixture.Create(99, 1, 1, [[1]]);
        var inspect = new Gr2MaterialInspection(_ => nullList ? null! : [null!], null,
            TestContext.Current.CancellationToken);
        Assert.Throws<InvalidDataException>(() => inspect.AddMaterial(0, default, "x", texture));
        Assert.Empty(inspect.Materials);
    }

    /// <summary>The aggregate image count includes external candidates before embedded constituents.</summary>
    [Fact]
    public void EmbeddedConstituentsCannotExceedRemainingImageCount()
    {
        var texture = Gr2MipTextureFixture.Create(99, 1, 1, [[1]]);
        var external = Enumerable.Repeat(Encoded("same", []), 65_536).ToArray();
        var inspect = new Gr2MaterialInspection(_ => external, null, TestContext.Current.CancellationToken);
        Assert.Throws<NotSupportedException>(() => inspect.AddMaterial(0, default, "x", texture));
        Assert.Empty(inspect.Materials);
    }

    /// <summary>Creates deliberately undecodable source bytes so a pixel conversion would make these tests fail.</summary>
    private static SceneImage Encoded(string name, byte[] bytes) => new(name,
        new SceneImageSource("fixture-encoded", new SceneTextureDescriptor(), new SceneImagePayload("fixture-encoded", bytes)));
}
