// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks owned encoded Granny 2 source snapshots, original table order and bounded admission.</summary>
public sealed class Gr2AppearanceMetadataTests
{
    /// <summary>Real container parsing retains header bit patterns and unsorted table rows without borrowing mutable arrays.</summary>
    [Fact]
    public void PreservesParsedHeaderSectionsAndTablesInOwnedPackets()
    {
        var (tree, file) = Fixture();
        var source = tree.File.Container;
        var first = source.Sections[0];
        var original = first.Data.ToArray();
        const string identity = "archive:pack/actor.gr2#occurrence=7\"é";
        var states = Gr2AppearanceMetadata.Capture(tree, null, identity, "unused", TestContext.Current.CancellationToken);

        Assert.Equal(3, states.Count);
        Assert.All(states, state =>
        {
            Assert.Equal(SceneElementKind.Document, state.Target.Kind);
            Assert.Equal(1, state.Version);
            Assert.True(state.HasRawContent);
        });
        var header = JsonNode.Parse(states[0].PayloadJson)!;
        Assert.Equal("awt.gr2.appearance-container", states[0].Kind);
        Assert.Equal(identity, header["sourceIdentity"]!.GetValue<string>());
        Assert.Equal("model", header["role"]!.GetValue<string>());
        Assert.Equal(0, header["sourceOrdinal"]!.GetValue<int>());
        Assert.Equal("fixture.gr2", header["sourceName"]!.GetValue<string>());
        Assert.Equal(0xf123abcdu, header["crc"]!.GetValue<uint>());
        Assert.Contains("unparsed header fields", header["retention"]!.GetValue<string>());
        Assert.Equal(
            [176u, 0, 6, 344, 0xf123abcd, 88, 0, 0, 0, 64, 0x8000000b, 2, 4, 0, uint.MaxValue, 0x80000000, 0x7fc00123],
            Words(states[0].CopyRawContent()));

        var section = JsonNode.Parse(states[1].PayloadJson)!;
        Assert.Equal("awt.gr2.appearance-section", states[1].Kind);
        Assert.Equal(0, section["sectionOrdinal"]!.GetValue<int>());
        Assert.Equal(0, section["sectionIndex"]!.GetValue<int>());
        Assert.Equal(96, section["encodedLength"]!.GetValue<int>());
        var raw = states[1].CopyRawContent();
        Assert.Equal([0u, 0, 232, 96, 96, 4, 80, 88, 176, 2, 200, 2, 96], Words(raw.AsSpan(0, 52)));
        Assert.Equal(original, raw.AsSpan(52, 96).ToArray());
        Assert.Equal([80u, 1, 0, 76, 1, 4, 2, 64, 0, 0, 1, 68, 0, 0], Words(raw.AsSpan(148)));
        Assert.Equal(1, JsonNode.Parse(states[2].PayloadJson)!["sectionOrdinal"]!.GetValue<int>());
        Assert.Equal(source.Sections[1].Data.ToArray(), states[2].CopyRawContent().AsSpan(52).ToArray());

        Array.Fill(file, (byte)0xff);
        ((Gr2Relocation[])first.Relocations)[0] = new(4, new(0, 8));
        ((Gr2Marshalling[])first.Marshalling)[0] = new(99, 4, new(0, 8));
        ((uint[])source.ExtraTags)[0] = 123;
        Assert.Equal(raw, states[1].CopyRawContent());
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(states[0].CopyRawContent().AsSpan(52)));
        raw[52] = 0xff;
        Assert.Equal(original, states[1].CopyRawContent().AsSpan(52, 96).ToArray());
    }

    /// <summary>Explicit clips retain a distinct role even when the same parsed object is supplied for both inputs.</summary>
    [Fact]
    public void ExplicitAnimationRetainsItsRoleAndIdentityWithoutInventingAbsentSources()
    {
        var (tree, _) = Fixture();
        var states = Gr2AppearanceMetadata.Capture(tree, tree, "model:3", "animation:9", TestContext.Current.CancellationToken);
        Assert.Equal(6, states.Count);
        var animation = JsonNode.Parse(states[3].PayloadJson)!;
        Assert.Equal("animation", animation["role"]!.GetValue<string>());
        Assert.Equal("animation:9", animation["sourceIdentity"]!.GetValue<string>());
        Assert.Equal(1, animation["sourceOrdinal"]!.GetValue<int>());
        Assert.Equal(0, JsonNode.Parse(states[4].PayloadJson)!["sectionOrdinal"]!.GetValue<int>());
        Assert.Equal(states[1].CopyRawContent(), states[4].CopyRawContent());
        var modelOnly = Gr2AppearanceMetadata.Capture(tree, null, null, "semantic-only", TestContext.Current.CancellationToken);
        Assert.Equal(3, modelOnly.Count);
        Assert.Null(JsonNode.Parse(modelOnly[0].PayloadJson)!["sourceIdentity"]);
        Assert.All(modelOnly, state => Assert.Equal("model", JsonNode.Parse(state.PayloadJson)!["role"]!.GetValue<string>()));
    }

    /// <summary>An encoded empty compressed section is retained even though the expanded tree has no bytes for it.</summary>
    [Fact]
    public void CapturesStoredCompressedBytesInsteadOfExpandedSectionBuffers()
    {
        var (template, _) = Fixture();
        byte[] encoded = [0x00, 0x80, 0xff, 0x7f];
        var empty = Section(1, encoded, Gr2Compression.Oodle0, expandedSize: 0);
        var source = Container([Section(0, new byte[96]), empty], template.File.Container);
        var tree = Gr2TypeTree.Parse(source);
        Assert.Empty(tree.File.Sections[1].Data.ToArray());

        var states = Gr2AppearanceMetadata.Capture(tree, null, null, null, TestContext.Current.CancellationToken);

        Assert.Equal(encoded, states[2].CopyRawContent().AsSpan(52).ToArray());
        var metadata = JsonNode.Parse(states[2].PayloadJson)!;
        Assert.Equal((uint)Gr2Compression.Oodle0, metadata["compression"]!.GetValue<uint>());
        Assert.Equal(0, metadata["expandedDataSize"]!.GetValue<int>());
        Assert.Equal(4, metadata["encodedLength"]!.GetValue<int>());
    }

    /// <summary>Excess raw bytes and row counts fail admission with small aliased inputs before any retained packet allocation.</summary>
    [Theory]
    [InlineData(8192, 16 * 1024, "aggregate")]
    [InlineData(65536, 96, "rows")]
    public void RejectsOversizedRetentionBeforeCopying(int count, int dataLength, string reason)
    {
        var (template, _) = Fixture();
        var section = Section(0, new byte[dataLength]);
        var sections = new List<Gr2Section> { section };
        var tree = Gr2TypeTree.Parse(Container(sections, template.File.Container));
        // Extend the borrowed container after parsing to exercise admission without expanding thousands of sections.
        sections.AddRange(Enumerable.Repeat(section, count - 1));
        var error = Assert.Throws<NotSupportedException>(() => Gr2AppearanceMetadata.Capture(
            tree, null, null, null, TestContext.Current.CancellationToken));
        Assert.Contains(reason, error.Message);
    }

    /// <summary>Bounded identities and cancellation reject capture without changing source contents.</summary>
    [Fact]
    public void RejectsLongIdentityAndHonorsCancellation()
    {
        var (tree, file) = Fixture();
        var before = (byte[])file.Clone();
        Assert.Throws<NotSupportedException>(() => Gr2AppearanceMetadata.Capture(
            tree, null, new string('x', 32769), null, TestContext.Current.CancellationToken));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => Gr2AppearanceMetadata.Capture(tree, null, null, null, canceled.Token));
        Assert.Equal(before, file);
    }

    /// <summary>Builds a valid two-section encoded container with high-bit values and deliberately unsorted relocation entries.</summary>
    private static (Gr2TypeTree Tree, byte[] Bytes) Fixture()
    {
        var bytes = new byte[344];
        byte[] magic = [0xb8, 0x67, 0xb0, 0xca, 0xf8, 0x6d, 0xb1, 0x0f, 0x84, 0x72, 0x8c, 0x7e, 0x5e, 0x19, 0, 0x1e];
        magic.CopyTo(bytes, 0);
        Put(bytes, 16, [176, 0, 0, 0, 6, 344, 0xf123abcd, 56, 2, 0, 0, 0, 64, 0x8000000b, 0, uint.MaxValue, 0x80000000, 0x7fc00123]);
        Put(bytes, 88, [0, 232, 96, 96, 4, 80, 88, 176, 2, 200, 2]);
        Put(bytes, 132, [0, 328, 16, 16, 4, 0, 16, 328, 0, 328, 0]);
        Put(bytes, 176, [80, 1, 0, 76, 1, 4, 2, 64, 0, 0, 1, 68, 0, 0]);
        Put(bytes, 328, [0x7fc00123, 0x80000000, 0xffffffff, 0x3f800000]);
        return (Gr2TypeTree.Parse(Gr2Container.Parse(bytes, "fixture.gr2")), bytes);
    }

    /// <summary>Creates a small section for isolated expanded-container admission and compressed-data checks.</summary>
    private static Gr2Section Section(int index, byte[] bytes, Gr2Compression compression = Gr2Compression.None,
        int? expandedSize = null) => new()
    {
        Index = index, Compression = compression, DataOffset = 0, DataSize = bytes.Length,
        ExpandedDataSize = expandedSize ?? bytes.Length, Alignment = 4,
        First16Bit = 0, First8Bit = expandedSize ?? bytes.Length, RelocationsOffset = 0, Relocations = [],
        MarshallingOffset = 0, Marshalling = [], Data = bytes
    };

    /// <summary>Supplies already-parsed header fields while keeping test-controlled section storage borrowed.</summary>
    private static Gr2Container Container(IReadOnlyList<Gr2Section> sections, Gr2Container template) => new()
    {
        Name = template.Name, HeaderSize = template.HeaderSize, HeaderFormat = template.HeaderFormat,
        Version = template.Version, TotalSize = template.TotalSize, Crc = template.Crc,
        SectionArrayOffset = template.SectionArrayOffset, RootTypeDefinition = template.RootTypeDefinition,
        RootObject = template.RootObject, TypeTag = template.TypeTag, ExtraTags = template.ExtraTags, Sections = sections
    };

    /// <summary>Writes explicit integer bit patterns into synthetic encoded input.</summary>
    private static void Put(byte[] bytes, int offset, ReadOnlySpan<uint> values)
    {
        foreach (var value in values)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
            offset += 4;
        }
    }

    /// <summary>Reads packet words independently of the production serializer without changing signed or floating bit patterns.</summary>
    private static uint[] Words(ReadOnlySpan<byte> bytes)
    {
        var result = new uint[bytes.Length / 4];
        for (var index = 0; index < result.Length; index++)
            result[index] = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(index * 4)..]);
        return result;
    }
}
