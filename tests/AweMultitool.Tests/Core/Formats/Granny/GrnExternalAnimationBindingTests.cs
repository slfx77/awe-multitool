using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks exact external bone identities independently of transform values, traversal order, and track order.</summary>
public sealed class GrnExternalAnimationBindingTests
{
    /// <summary>Different file-local object IDs, bone orders and track orders still identify the same authored hierarchy.</summary>
    [Fact]
    public void PermutedObjectBoneAndTrackOrdersMapByAuthoredName()
    {
        var model = File(["root", "arm", "hand"], [3, 1, 2], [2, 1, 1]);
        var source = File(["hand", "root", "arm"], [3, 1, 2], [2, 0, 2]);
        var clip = Clip(2, 3, 1);
        var modelPayloads = model.Body!.Records.Select(record => record.Payload.ToArray()).ToArray();
        var sourcePayloads = source.Body!.Records.Select(record => record.Payload.ToArray()).ToArray();

        var result = GrnExternalAnimationBinding.Resolve(model, source, clip);

        Assert.Equal<int>([2, 0, 1], result);
        result[0] = -1;
        Assert.Equal<int>([2, 0, 1], GrnExternalAnimationBinding.Resolve(model, source, clip));
        for (var index = 0; index < modelPayloads.Length; index++)
            Assert.Equal(modelPayloads[index], model.Body.Records[index].Payload.ToArray());
        for (var index = 0; index < sourcePayloads.Length; index++)
            Assert.Equal(sourcePayloads[index], source.Body.Records[index].Payload.ToArray());
        Assert.Equal<uint>([2, 3, 1], clip.Tracks.Select(track => track.ObjectId));
    }

    /// <summary>Unmatched target bones keep minus one while valid source-only helper tracks are not copied into the target.</summary>
    [Fact]
    public void PartialMapRetainsTargetRestAndIgnoresSourceOnlyHelpers()
    {
        var model = File(["root", "shared", "targetOnly"], [1, 2, 3], [0, 0, 1]);
        var source = File(["root", "shared", "sourceOnly"], [1, 2, 3], [0, 0, 0]);
        Assert.Equal<int>([1, 2, -1], GrnExternalAnimationBinding.Resolve(model, source, Clip(3, 1, 2)));
    }

    /// <summary>Case-distinct authored names remain distinct rather than colliding in a case-insensitive lookup.</summary>
    [Fact]
    public void AuthoredNamesUseOrdinalCaseSensitiveIdentity()
    {
        var model = File(["root", "Root"], [1, 2], [0, 0]);
        var source = File(["root", "Root"], [1, 2], [0, 0]);
        Assert.Equal<int>([1, 0], GrnExternalAnimationBinding.Resolve(model, source, Clip(2, 1)));
        Assert.Throws<InvalidDataException>(() => GrnExternalAnimationBinding.Resolve(
            File(["root"], [1], [0]), File(["Root"], [1], [0]), Clip(1)));
    }

    /// <summary>Duplicate authored names in either file reject the whole binding, including otherwise valid shared names.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DuplicateNamesAreRejectedInBothFiles(bool targetDuplicate)
    {
        var valid = File(["root", "arm"], [1, 2], [0, 0]);
        var duplicate = File(["root", "root"], [1, 2], [0, 0]);
        Assert.Throws<InvalidDataException>(() => GrnExternalAnimationBinding.Resolve(
            targetDuplicate ? duplicate : valid, targetDuplicate ? valid : duplicate, Clip(1, 2)));
    }

    /// <summary>A matching name cannot bind across different named parents or a root-to-child mismatch.</summary>
    [Fact]
    public void MatchedParentAndRootRelationshipsMustAgree()
    {
        var model = File(["root", "other", "hand"], [1, 2, 3], [0, 0, 0]);
        var differentParent = File(["root", "other", "hand"], [1, 2, 3], [0, 0, 1]);
        Assert.Throws<InvalidDataException>(() => GrnExternalAnimationBinding.Resolve(model, differentParent, Clip(1, 2, 3)));
        var targetRoot = File(["root"], [1], [0]);
        var sourceChild = File(["root", "helper"], [1, 2], [1, 1]);
        Assert.Throws<InvalidDataException>(() => GrnExternalAnimationBinding.Resolve(targetRoot, sourceChild, Clip(1, 2)));
    }

    /// <summary>Out-of-range parents, truncated parent words, and cycles fail in either complete source forest.</summary>
    [Theory]
    [InlineData(false, "range")]
    [InlineData(true, "range")]
    [InlineData(false, "truncated")]
    [InlineData(true, "truncated")]
    [InlineData(false, "cycle")]
    [InlineData(true, "cycle")]
    public void InvalidParentReferencesAndCyclesAreRejected(bool targetInvalid, string kind)
    {
        var valid = File(["root", "arm"], [1, 2], [0, 0]);
        var invalidParent = kind == "range" ? Words(uint.MaxValue) : [0, 0, 0];
        var invalid = kind == "cycle"
            ? File(["root", "arm"], [1, 2], [1, 0])
            : RewriteFirst(valid, 0x0506, invalidParent);
        Assert.Throws<InvalidDataException>(() => GrnExternalAnimationBinding.Resolve(
            targetInvalid ? invalid : valid, targetInvalid ? valid : invalid, Clip(1, 2)));
    }

    /// <summary>Invalid source-only branches are checked even though their names would not produce target tracks.</summary>
    [Fact]
    public void UnmappedSourceCycleCannotEscapeValidation()
    {
        var model = File(["root"], [1], [0]);
        var source = File(["root", "helperA", "helperB"], [1, 2, 3], [0, 2, 1]);
        Assert.Throws<InvalidDataException>(() => GrnExternalAnimationBinding.Resolve(model, source, Clip(1, 2, 3)));
    }

    /// <summary>Absent maps and malformed object or metadata references never fall back to ordering or transforms.</summary>
    [Theory]
    [InlineData(false, "absent")]
    [InlineData(true, "absent")]
    [InlineData(false, "object")]
    [InlineData(true, "object")]
    [InlineData(false, "metadata")]
    [InlineData(true, "metadata")]
    public void InvalidExplicitIdentityTablesAreRejected(bool targetInvalid, string kind)
    {
        var valid = File(["root", "arm"], [1, 2], [0, 0]);
        var invalid = kind switch
        {
            "absent" => RewriteFirst(valid, 0x0c02, null),
            "object" => RewriteFirst(valid, 0x0c02, Words(1, 1)),
            _ => RewriteFirst(valid, 0x0f04, Words(0))
        };
        Assert.Throws<InvalidDataException>(() => GrnExternalAnimationBinding.Resolve(
            targetInvalid ? invalid : valid, targetInvalid ? valid : invalid, Clip(1, 2)));
    }

    /// <summary>Source clip references must match the source's explicit skeleton table before cross-file names are considered.</summary>
    [Theory]
    [InlineData(1u, 1u)]
    [InlineData(1u, 3u)]
    [InlineData(0u, 2u)]
    public void MalformedClipReferencesAreRejected(uint first, uint second)
    {
        var file = File(["root", "arm"], [1, 2], [0, 0]);
        Assert.Throws<InvalidDataException>(() => GrnExternalAnimationBinding.Resolve(file, file, Clip(first, second)));
    }

    /// <summary>An empty overlap is an explicit binding failure, rather than a successful all-rest animation.</summary>
    [Fact]
    public void NoOverlapIsRejected()
    {
        Assert.Throws<InvalidDataException>(() => GrnExternalAnimationBinding.Resolve(
            File(["target"], [1], [0]), File(["source"], [1], [0]), Clip(1)));
    }

    /// <summary>A long valid chain is resolved without recursive parent traversal or reliance on parent-first bone order.</summary>
    [Fact]
    public void LongReversedHierarchyIsValidatedIteratively()
    {
        const int count = 2048;
        var names = Enumerable.Range(0, count).Select(index => $"bone{index}").ToArray();
        var ids = Enumerable.Range(1, count).Select(index => (uint)index).ToArray();
        var parents = Enumerable.Range(0, count).Select(index => (uint)Math.Min(count - 1, index + 1)).ToArray();
        var file = File(names, ids, parents);
        var result = GrnExternalAnimationBinding.Resolve(file, file, Clip(ids.Reverse().ToArray()));
        Assert.Equal(Enumerable.Range(0, count).Reverse(), result);
    }

    /// <summary>Constructs a complete reference tree with metadata/object order independent from skeleton order.</summary>
    /// <param name="names">Authored metadata names in one-based object identity order.</param>
    /// <param name="boneIds">One-based object references in 0506 bone order.</param>
    /// <param name="parents">Zero-based parent references in bone order, with self-parent roots.</param>
    /// <returns>A synthetic Granny body exercising the production identity readers.</returns>
    private static GrannyFile File(string[] names, uint[] boneIds, uint[] parents)
    {
        var text = Encoding.ASCII.GetBytes("__ObjectName\0" + string.Join('\0', names) + "\0");
        var records = new List<GrannyRecord>
        {
            Record(0x0200, Words((uint)names.Length + 1, (uint)text.Length).Concat(text).ToArray()),
            Record(0x0507, descendants: parents.Length + 1), Record(0x0505, descendants: parents.Length)
        };
        records.AddRange(parents.Select(parent => Record(0x0506, Words(parent))));
        records.Add(Record(0x0c08, Words(1)));
        records.Add(Record(0x0c02, Words(boneIds)));
        records.Add(Record(0x0b01, descendants: 2 * names.Length));
        for (var index = 0; index < names.Length; index++)
        {
            records.Add(Record(0x0b00, descendants: 1));
            records.Add(Record(0x0f04, Words((uint)index + 1)));
        }
        records.Add(Record(0x0f03, descendants: 3 * names.Length));
        for (var index = 0; index < names.Length; index++)
        {
            records.Add(Record(0x0f00, descendants: 2));
            records.Add(Record(0x0f01, Words(0), 1));
            records.Add(Record(0x0f02, Words(0, (uint)index + 1)));
        }
        return new GrannyFile { Name = "synthetic.grn", Sections = [new GrannySection { Tag = GrannyFile.BodySectionTag, Records = records }] };
    }

    /// <summary>Replaces or removes one root-level or leaf payload without mutating the original fixture.</summary>
    /// <param name="file">The valid fixture to copy.</param><param name="code">The first matching record to modify.</param>
    /// <param name="payload">Replacement bytes, or null to remove the optional root-level identity table.</param>
    /// <returns>An independent record list with the requested malformed input.</returns>
    private static GrannyFile RewriteFirst(GrannyFile file, int code, byte[]? payload)
    {
        var records = file.Body!.Records.ToList();
        var index = records.FindIndex(record => record.Code == code);
        if (payload is null) records.RemoveAt(index);
        else records[index] = Record((uint)code, payload, records[index].DescendantCount);
        return new GrannyFile { Name = file.Name, Sections = [new GrannySection { Tag = GrannyFile.BodySectionTag, Records = records }] };
    }

    /// <summary>Creates exact source-track identities with empty transforms so transforms cannot influence binding.</summary>
    /// <param name="ids">One-based source object references in clip-track order.</param><returns>The synthetic source clip.</returns>
    private static GrnClip Clip(params uint[] ids) => new()
    {
        Name = "external",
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

    /// <summary>Creates a source record with owned bytes and an explicit subtree count.</summary>
    /// <param name="code">The source record tag.</param><param name="payload">Owned raw bytes, or empty.</param>
    /// <param name="descendants">Following records within this record's subtree.</param><returns>The synthetic record.</returns>
    private static GrannyRecord Record(uint code, byte[]? payload = null, int descendants = 0) =>
        new() { Tag = 0xca5e0000 | code, Payload = payload ?? [], DescendantCount = descendants };

    /// <summary>Encodes little-endian reference words without relying on host byte order.</summary>
    /// <param name="values">The source words.</param><returns>Owned raw bytes.</returns>
    private static byte[] Words(params uint[] values)
    {
        var bytes = new byte[values.Length * sizeof(uint)];
        for (var index = 0; index < values.Length; index++)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(index * sizeof(uint)), values[index]);
        return bytes;
    }
}
