// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks original image ownership and unresolved Granny interpretation without pixel preparation.</summary>
public sealed class GrnMaterialInspectionTests
{
    /// <summary>Even undecodable pixel bodies remain exact original records and do not require a PNG or Bink decoder.</summary>
    /// <param name="format">The supported source header's encoding identifier.</param>
    [Theory]
    [InlineData(0u)]
    [InlineData(4u)]
    [InlineData(5u)]
    public void EmbeddedHeadersAndBodiesRemainOriginal(uint format)
    {
        var original = PixelRecord(2, 3, format, [0x11, 0x22, 0x33]);
        var expected = original.Payload.ToArray();
        var result = Inspect([new GrnTextureSource("original.tga", [original])]);
        var image = Assert.Single(result.SourceImages!);
        Assert.Empty(result.Textures);
        Assert.Empty(result.Samplers);
        Assert.Equal(expected, image.Source!.Original!.CopyContent());
        Assert.Equal(2, image.Source.Descriptor.Width);
        Assert.Equal(3, image.Source.Descriptor.Height);
        Assert.Equal(format.ToString(System.Globalization.CultureInfo.InvariantCulture), image.Source.Descriptor.PixelFormatCode);
        Assert.Equal(SceneAlphaMeaning.Unknown, image.Source.Descriptor.AlphaMeaning);
        Assert.Null(image.Source.StandardPayload);
        Assert.Equal("fixture:model/occurrence:2", image.Source.Location!.SourceIdentity);
        Assert.NotNull(result.Materials[0].Source!.RequiredPreparation);
        Assert.Null(result.Materials[0].Texture);
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsMemory(original.Payload);
        bytes.Span.Clear();
        Assert.Equal(expected, image.Source.Original.CopyContent());
    }

    /// <summary>Truncated headers and unrepresentable dimensions remain unknown while their original bytes remain available.</summary>
    [Fact]
    public void MalformedAndUnknownEncodingCandidatesAreNotDropped()
    {
        var unknown = PixelRecord(uint.MaxValue, 0, 777, []);
        var shortRecord = new GrannyRecord { Tag = 0xca5e0303, DescendantCount = 0, Payload = new byte[] { 7, 8 } };
        var result = Inspect([new GrnTextureSource(null, [shortRecord, unknown])]);
        Assert.Equal(2, result.SourceImages!.Count);
        Assert.Null(result.SourceImages[0].Source!.Descriptor.PixelFormatCode);
        var descriptor = result.SourceImages[1].Source!.Descriptor;
        Assert.Null(descriptor.Width);
        Assert.Null(descriptor.Height);
        Assert.Equal("777", descriptor.PixelFormatCode);
        Assert.Equal(SceneTextureChannels.Unknown, descriptor.Channels);
        using var metadata = JsonDocument.Parse(result.SourceImages[1].ExtrasJson!);
        Assert.Equal(uint.MaxValue, metadata.RootElement.GetProperty("declaredWidth").GetUInt32());
    }

    /// <summary>Failed-first candidates and all external alternatives survive in their original precedence without choosing a texture.</summary>
    [Fact]
    public void CandidateOrderAndOriginalNamesRemainExplicit()
    {
        var external = new List<SceneImage> { Encoded("bad-first", [0]), Encoded("good-second", [1, 2]) };
        var calls = 0;
        var result = Inspect([new GrnTextureSource("original-name.bmp", [PixelRecord(1, 1, 99, [])])], name =>
        {
            Assert.Equal("original-name.bmp", name);
            calls++;
            return external;
        });
        external.Clear();
        Assert.Equal(1, calls);
        Assert.Equal(3, result.SourceImages!.Count);
        Assert.Equal("bad-first", result.SourceImages[1].Name);
        Assert.Equal("good-second", result.SourceImages[2].Name);
        using var state = JsonDocument.Parse(result.NativeStates[0].PayloadJson);
        var root = state.RootElement;
        Assert.Equal("original-name.bmp", root.GetProperty("originalFileName").GetString());
        var candidates = root.GetProperty("candidates");
        Assert.Equal(3, candidates.GetArrayLength());
        Assert.Equal("embedded", candidates[0].GetProperty("origin").GetString());
        Assert.Equal("external", candidates[1].GetProperty("origin").GetString());
        Assert.Equal(0, candidates[1].GetProperty("ordinal").GetInt32());
        Assert.Equal(2, candidates[2].GetProperty("imageIndex").GetInt32());
        Assert.Null(result.Materials[0].Texture);
        Assert.Equal("awt.grn.material-preparation", result.Materials[0].Source!.RequiredPreparation!.Code);
        Assert.DoesNotContain(typeof(GrnMaterialPreparation).GetFields(System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public),
            field => typeof(Delegate).IsAssignableFrom(field.FieldType));
    }

    /// <summary>A slot with neither embedded content nor resolved external candidates stays explicitly missing.</summary>
    [Fact]
    public void MissingCandidatesAreRetainedAsAnUnresolvedSlot()
    {
        var result = Inspect([new GrnTextureSource("missing.dds", [])]);
        Assert.Empty(result.SourceImages!);
        Assert.NotNull(result.Materials[0].Source!.RequiredPreparation);
        using var state = JsonDocument.Parse(result.NativeStates[0].PayloadJson);
        Assert.True(state.RootElement.GetProperty("missingCandidates").GetBoolean());
    }

    /// <summary>Untextured source factors retain the existing appearance and require no image interpretation.</summary>
    [Fact]
    public void UntexturedMaterialRetainsFactorsWithoutPreparationRequirement()
    {
        var color = new Vector4(.1f, .2f, .3f, .4f);
        var result = GrnMaterialInspection.Prepare([new GrnMaterialSource(color, null)], [], null,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(color, result.Materials[0].BaseColor);
        Assert.Null(result.Materials[0].Source);
        Assert.True(result.Materials[0].DoubleSided);
        Assert.True(result.IsInspection);
        Assert.Empty(result.SourceImages!);
    }

    /// <summary>Cancellation before work or during an external callback prevents publication and further resolution.</summary>
    [Fact]
    public void CancellationIsCheckedBeforeAndAfterTheBorrowedResolver()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var calls = 0;
        Assert.Throws<OperationCanceledException>(() => GrnMaterialInspection.Prepare([], [], _ =>
        {
            calls++;
            return [];
        }, cancellationToken: cancellation.Token));
        Assert.Equal(0, calls);
        using var during = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => GrnMaterialInspection.Prepare([new GrnMaterialSource(Vector4.One, 0)],
            [new GrnTextureSource("one", []), new GrnTextureSource("two", [])], _ =>
            {
                calls++;
                during.Cancel();
                return [];
            }, cancellationToken: during.Token));
        Assert.Equal(1, calls);
    }

    /// <summary>Repeated candidate references count toward the inclusive retained-byte budget without allocating another full payload.</summary>
    [Fact]
    public void AggregateImageBytesIncludeEveryRetainedOccurrence()
    {
        var image = Encoded("same", new byte[1024 * 1024]);
        var exact = Inspect([new GrnTextureSource("same", [])], _ => Enumerable.Repeat(image, 512).ToArray());
        Assert.Equal(512, exact.SourceImages!.Count);
        Assert.Throws<NotSupportedException>(() => Inspect([new GrnTextureSource("same", [])],
            _ => Enumerable.Repeat(image, 513).ToArray()));
    }

    /// <summary>Oversized external candidate tables are rejected before individual images or decoder content are inspected.</summary>
    [Fact]
    public void ExternalCandidateCountIsBounded()
    {
        var image = Encoded("same", []);
        Assert.Throws<NotSupportedException>(() => Inspect([new GrnTextureSource("same", [])],
            _ => Enumerable.Repeat(image, GrnMaterialInspection.MaximumEntries + 1).ToArray()));
    }

    /// <summary>The shared preparation path keeps the same geometry and rejects legacy projection only for inspection.</summary>
    [Fact]
    public void InspectionSharesGeometryWhileConversionRetainsItsLegacyPath()
    {
        var file = GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]);
        var inspected = GrnModelBuilder.InspectModel(file, "model", cancellationToken: TestContext.Current.CancellationToken)!;
        var prepared = GrnModelBuilder.PrepareModel(file, "model", cancellationToken: TestContext.Current.CancellationToken)!;
        Assert.Equal(prepared.Geometry[0].Indices, inspected.Geometry[0].Indices);
        Assert.Equal(prepared.Geometry[0].Vertices, inspected.Geometry[0].Vertices);
        Assert.Equal(prepared.Skeleton.Skin.InverseBindMatrices, inspected.Skeleton.Skin.InverseBindMatrices);
        Assert.Throws<NotSupportedException>(() => inspected.ToLegacyDocument(TestContext.Current.CancellationToken));
        Assert.NotEmpty(prepared.ToLegacyDocument(TestContext.Current.CancellationToken).Meshes);
        Assert.Null(prepared.Materials.SourceImages);
        Assert.Empty(prepared.Materials.NativeStates);
        Assert.False(prepared.Materials.IsInspection);
    }

    /// <summary>Calls production inspection with one textured material and a stable occurrence identity.</summary>
    private static GrnMaterialPreparation Inspect(GrnTextureSource[] textures,
        Func<string, IReadOnlyList<SceneImage>>? resolver = null) =>
        GrnMaterialInspection.Prepare([new GrnMaterialSource(Vector4.One, 0)], textures, resolver,
            "fixture:model/occurrence:2", TestContext.Current.CancellationToken);

    /// <summary>Creates an owned source payload which need not be decodable.</summary>
    private static SceneImage Encoded(string name, byte[] bytes) => new(name,
        new SceneImageSource("fixture", new SceneTextureDescriptor(), new SceneImagePayload("fixture", bytes),
            origin: SceneImageOrigin.SourceReference));

    /// <summary>Constructs an exact original pixel header followed by deliberately unconstrained encoded bytes.</summary>
    private static GrannyRecord PixelRecord(uint width, uint height, uint format, byte[] body)
    {
        var bytes = new byte[12 + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, width);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), height);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), format);
        body.CopyTo(bytes, 12);
        return new GrannyRecord { Tag = 0xca5e0303, DescendantCount = 0, Payload = bytes };
    }
}
