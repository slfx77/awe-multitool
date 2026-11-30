using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks explicit skeleton/track references and rejects malformed identities without heuristic fallback.</summary>
public sealed class GrnSkeletonIdentityTests
{
    /// <summary>Permuted tracks follow object IDs even when every transform is identical.</summary>
    [Fact]
    public void TrackOrderAndTransformSimilarityDoNotDetermineBoneIdentity()
    {
        var map = Assert.IsType<GrnSkeletonIdentityMap>(GrnSkeletonIdentityMap.Read(Body([2, 1]), 2));
        Assert.Equal<uint>([2, 1], map.BoneObjectIds);
        Assert.Equal<string>(["child", "root"], map.BoneNames);
        Assert.Equal<int>([1, 0], map.MatchTracks(Clip(1, 2)));
        Assert.Equal<int>([0, 1], map.MatchTracks(Clip(2, 1)));
    }

    /// <summary>Missing, repeated and out-of-range track IDs cannot silently select a similar bind transform.</summary>
    [Theory]
    [InlineData(1u, 1u)]
    [InlineData(1u, 3u)]
    [InlineData(0u, 2u)]
    public void InvalidTrackReferencesAreRejected(uint first, uint second)
    {
        var map = GrnSkeletonIdentityMap.Read(Body([2, 1]), 2)!;
        Assert.Throws<InvalidDataException>(() => map.MatchTracks(Clip(first, second)));
    }

    /// <summary>Present malformed skeleton maps fail; absent maps alone retain the existing compatibility path.</summary>
    [Theory]
    [InlineData(1u, 1u)]
    [InlineData(1u, 3u)]
    [InlineData(0u, 2u)]
    public void InvalidBoneReferencesDoNotFallBack(uint first, uint second) =>
        Assert.Throws<InvalidDataException>(() => GrnSkeletonIdentityMap.Read(Body([first, second]), 2));

    /// <summary>Absent and truncated tables remain distinguishable.</summary>
    [Fact]
    public void OnlyAbsentTablesReturnNull()
    {
        Assert.Null(GrnSkeletonIdentityMap.Read(new GrannySection { Tag = 0, Records = [] }, 2));
        Assert.Throws<InvalidDataException>(() => GrnSkeletonIdentityMap.Read(Body([1]), 2));
    }

    /// <summary>Builds two named source objects, with skeleton order supplied independently from metadata order.</summary>
    /// <param name="ids">One-based object references in bone order.</param><returns>The complete synthetic reference tree.</returns>
    private static GrannySection Body(uint[] ids)
    {
        var text = Encoding.ASCII.GetBytes("__ObjectName\0root\0child\0");
        var strings = Words(3, (uint)text.Length).Concat(text).ToArray();
        return new GrannySection
        {
            Tag = 0,
            Records =
            [
                Record(0x0200, strings),
                Record(0x0507, descendants: 1), Record(0x0505),
                Record(0x0c08, Words(1)), Record(0x0c02, Words(ids)),
                Record(0x0b01, descendants: 4),
                Record(0x0b00, descendants: 1), Record(0x0f04, Words(1)),
                Record(0x0b00, descendants: 1), Record(0x0f04, Words(2)),
                Record(0x0f03, descendants: 6),
                Record(0x0f00, descendants: 2), Record(0x0f01, Words(0), 1), Record(0x0f02, Words(0, 1)),
                Record(0x0f00, descendants: 2), Record(0x0f01, Words(0), 1), Record(0x0f02, Words(0, 2))
            ]
        };
    }

    /// <summary>Creates tracks with identical empty transforms and explicit authored IDs.</summary>
    /// <param name="ids">Track order and object references.</param><returns>A synthetic source clip.</returns>
    private static GrnClip Clip(params uint[] ids) => new()
    {
        Name = "identity",
        Duration = 0,
        Tracks = ids.Select(id => new GrnBoneCurves
        {
            ObjectId = id,
            PositionTimes = [],
            Positions = [],
            OrientationTimes = [],
            Orientations = [],
            ScaleTimes = [],
            Scales = []
        }).ToArray()
    };

    /// <summary>Creates a source record with a declared subtree and payload.</summary>
    /// <param name="code">Record tag.</param><param name="payload">Owned bytes, or empty.</param>
    /// <param name="descendants">Following records belonging to this node.</param><returns>The synthetic record.</returns>
    private static GrannyRecord Record(uint code, byte[]? payload = null, int descendants = 0) =>
        new() { Tag = 0xca5e0000 | code, Payload = payload ?? [], DescendantCount = descendants };

    /// <summary>Encodes little-endian source references without host-endian assumptions.</summary>
    /// <param name="values">Reference words.</param><returns>Owned encoded words.</returns>
    private static byte[] Words(params uint[] values)
    {
        var result = new byte[values.Length * 4];
        for (var index = 0; index < values.Length; index++)
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(index * 4), values[index]);
        return result;
    }
}
