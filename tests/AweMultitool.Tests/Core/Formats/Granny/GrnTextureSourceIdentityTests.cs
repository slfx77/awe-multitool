// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks exact Granny texture registration identity independently of external filename fallback.</summary>
public sealed class GrnTextureSourceIdentityTests
{
    /// <summary>The texture's metadata reference chooses its own exact name rather than the first object or filename stem.</summary>
    [Fact]
    public void RegistrationNameAndFileNameFollowTheSameExplicitMetadataObject()
    {
        const string registration = "  Sponge.Material  ";
        const string filename = @"D:\Artist\different-texture.bmp";
        var texture = Read(Source(registration, filename));

        Assert.Equal(registration, texture.RegistrationName);
        Assert.Equal(filename, texture.FileName);
        Assert.Empty(texture.PixelRecords);
    }

    /// <summary>Missing properties remain independently absent without deriving either value from the other.</summary>
    /// <param name="registration">The optional original registration property.</param>
    /// <param name="filename">The optional artist-machine filename property.</param>
    [Theory]
    [InlineData("sponge", null)]
    [InlineData(null, @"D:\Artist\sponge.bmp")]
    [InlineData(null, null)]
    public void MissingPropertiesRemainIndependent(string? registration, string? filename)
    {
        var texture = Read(Source(registration, filename));

        Assert.Equal(registration, texture.RegistrationName);
        Assert.Equal(filename, texture.FileName);
    }

    /// <summary>Absent or invalid metadata joins retain the source slot with unknown names instead of guessing.</summary>
    /// <param name="missing">The required metadata boundary omitted from this source.</param>
    [Theory]
    [InlineData("reference")]
    [InlineData("strings")]
    [InlineData("objects")]
    [InlineData("invalid-reference")]
    public void MissingMetadataRetainsTheUnnamedTextureSlot(string missing)
    {
        var texture = Read(Source("sponge", @"D:\Artist\sponge.bmp", missing));

        Assert.Null(texture.RegistrationName);
        Assert.Null(texture.FileName);
        Assert.Empty(texture.PixelRecords);
    }

    /// <summary>The preexisting two-argument constructor and deconstruction retain their original behavior.</summary>
    [Fact]
    public void ExistingConstructionLeavesRegistrationUnknown()
    {
        GrannyRecord[] pixels = [];
        var source = new GrnTextureSource("original.bmp", pixels);
        var (filename, records) = source;

        Assert.Equal("original.bmp", filename);
        Assert.Same(pixels, records);
        Assert.Null(source.RegistrationName);
    }

    /// <summary>Uses the production model-table join without preparing images or invoking a decoder.</summary>
    /// <param name="body">The independently assembled record tree.</param>
    /// <returns>The sole retained texture source.</returns>
    private static GrnTextureSource Read(GrannySection body)
    {
        Assert.True(GrnModelBuilder.TryReadModelTables(body, 1, out var sources,
            TestContext.Current.CancellationToken));
        return Assert.Single(sources.Textures);
    }

    /// <summary>Appends source metadata and one texture to the existing valid geometry fixture.</summary>
    /// <param name="registration">The exact value of __ObjectName, or null to omit that property.</param>
    /// <param name="filename">The independent value of __FileName, or null to omit that property.</param>
    /// <param name="missing">An optional missing metadata boundary or out-of-range object reference.</param>
    /// <returns>A complete model-table source with a decoy first metadata object and the referenced second object.</returns>
    internal static GrannySection Source(string? registration, string? filename, string? missing = null)
    {
        var body = GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]).Body!;
        var records = body.Records.ToList();
        if (missing != "strings")
        {
            var strings = new[] { "__ObjectName", "__FileName", "decoy", "wrong.bmp",
                registration ?? "unused-name", filename ?? "unused-file" };
            var text = Encoding.ASCII.GetBytes(string.Join('\0', strings) + '\0');
            var payload = new byte[8 + text.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)strings.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), (uint)text.Length);
            text.CopyTo(payload, 8);
            records.Add(Record(0x0200, payload));
        }
        if (missing != "objects")
        {
            var properties = new List<GrannyRecord>();
            if (registration is not null)
            {
                properties.Add(Record(0x0f01, Words(0), 1));
                properties.Add(Record(0x0f02, Words(0, 4)));
            }
            if (filename is not null)
            {
                properties.Add(Record(0x0f01, Words(1), 1));
                properties.Add(Record(0x0f02, Words(0, 5)));
            }
            records.Add(Record(0x0f03, [], 6 + properties.Count));
            records.Add(Record(0x0f00, [], 4));
            records.Add(Record(0x0f01, Words(0), 1));
            records.Add(Record(0x0f02, Words(0, 2)));
            records.Add(Record(0x0f01, Words(1), 1));
            records.Add(Record(0x0f02, Words(0, 3)));
            records.Add(Record(0x0f00, [], properties.Count));
            records.AddRange(properties);
        }
        var hasReference = missing != "reference";
        records.Add(Record(0x0304, [], hasReference ? 2 : 1));
        records.Add(Record(0x0301, [], hasReference ? 1 : 0));
        if (hasReference)
        {
            records.Add(Record(0x0f04, Words(missing == "invalid-reference" ? 3u : 2u)));
        }
        return new GrannySection { Tag = GrannyFile.BodySectionTag, Records = records };
    }

    /// <summary>Creates one original record with an explicit preorder descendant extent.</summary>
    /// <param name="code">The source record code without the common tag prefix.</param>
    /// <param name="payload">The original owned payload bytes.</param>
    /// <param name="descendants">The number of following records inside this subtree.</param>
    /// <returns>The synthetic source record.</returns>
    private static GrannyRecord Record(int code, byte[] payload, int descendants = 0) => new()
    {
        Tag = 0xca5e0000u | (uint)code,
        Payload = payload,
        DescendantCount = descendants
    };

    /// <summary>Encodes independent metadata indices in the source little-endian word layout.</summary>
    /// <param name="values">The exact source indices or type selectors.</param>
    /// <returns>The owned payload.</returns>
    private static byte[] Words(params uint[] values)
    {
        var payload = new byte[values.Length * 4];
        for (var index = 0; index < values.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(index * 4), values[index]);
        }
        return payload;
    }
}
