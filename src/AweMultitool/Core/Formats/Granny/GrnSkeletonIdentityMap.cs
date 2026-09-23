using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Resolves source skeleton slots and animation tracks through Granny 1's explicit object-reference tables.</summary>
/// <remarks>Object IDs are file-local identities. Authored names do not by themselves authorize animation retargeting.</remarks>
internal sealed class GrnSkeletonIdentityMap
{
    /// <summary>Retains privately created immutable bone-order identity and name snapshots.</summary>
    /// <param name="objectIds">One-based B00 object identities in 0506 bone order.</param>
    /// <param name="names">Metadata names reached through each B00 object's F04 reference.</param>
    private GrnSkeletonIdentityMap(uint[] objectIds, string[] names)
    {
        BoneObjectIds = Array.AsReadOnly(objectIds);
        BoneNames = Array.AsReadOnly(names);
    }

    /// <summary>Gets copied one-based B00 object references in the exact source skeleton's bone order.</summary>
    internal IReadOnlyList<uint> BoneObjectIds { get; }
    /// <summary>Gets copied authored names; duplicates remain distinct source objects and cannot imply cross-file bindings.</summary>
    internal IReadOnlyList<string> BoneNames { get; }

    /// <summary>Reads the C02 skeleton map and its metadata references without inferring order from names or transforms.</summary>
    /// <param name="body">The original Granny 1 body record tree.</param>
    /// <param name="boneCount">Number of 0506 records in the selected single source skeleton.</param>
    /// <returns>A validated map, or null only when no C02 table is present.</returns>
    /// <exception cref="InvalidDataException">A present table is malformed, ambiguous or refers outside its declared arrays.</exception>
    /// <remarks>Absent tables retain the existing self-contained-animation compatibility path. Invalid present tables
    /// never fall back to fingerprint matching. Time is bounded by the source record and metadata sizes.</remarks>
    internal static GrnSkeletonIdentityMap? Read(GrannySection body, int boneCount)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentOutOfRangeException.ThrowIfNegative(boneCount);
        var tables = body.OfCode(0x0c02).Take(2).ToArray();
        if (tables.Length == 0) return null;
        if (tables.Length != 1 || tables[0].Payload.Length != 4L * boneCount || boneCount == 0)
            throw new InvalidDataException("The Granny 1 skeleton identity table must contain one object reference per bone.");
        if (!GrnModelBuilder.TryDirectChildrenOfCode(body, 0x0507, 0x0505, out var skeletons) || skeletons.Length != 1 ||
            !GrnModelBuilder.TryDirectChildrenOfCode(body, 0x0b01, 0x0b00, out var objects) ||
            !GrnModelBuilder.TryDirectChildrenOfCode(body, 0x0f03, 0x0f00, out var metadata) ||
            !GrnModelBuilder.TryReadStrings(body, out var strings))
            throw new InvalidDataException("The Granny 1 skeleton identity tables require one skeleton and valid object metadata.");
        var bindings = body.OfCode(0x0c08).Take(2).ToArray();
        if (bindings.Length != 1 || bindings[0].Payload.Length != 4 || LittleEndian.U32(bindings[0].Payload.Span, 0) != 1)
            throw new InvalidDataException("The Granny 1 identity table does not identify the single source skeleton.");

        var ids = new uint[boneCount];
        var names = new string[boneCount];
        var seen = new HashSet<uint>();
        for (var bone = 0; bone < boneCount; bone++)
        {
            var id = LittleEndian.U32(tables[0].Payload.Span, bone * 4);
            if (id == 0 || id > objects.Length || !seen.Add(id))
                throw new InvalidDataException("The Granny 1 skeleton map contains an invalid or duplicate object reference.");
            if (!GrnModelBuilder.TryDirectChildren(body, objects[(int)id - 1], 0x0f04, out var references) ||
                references.Length != 1 || body.Records[references[0]].Payload.Length != 4)
                throw new InvalidDataException("A Granny 1 bone object must contain one metadata reference.");
            var reference = LittleEndian.U32(body.Records[references[0]].Payload.Span, 0);
            if (reference == 0 || reference > metadata.Length)
                throw new InvalidDataException("A Granny 1 bone metadata reference is outside its source object array.");
            var name = GrnModelBuilder.ReadMetadataString(body, metadata[(int)reference - 1], strings, "__ObjectName");
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidDataException("A Granny 1 bone object has no unambiguous authored name.");
            ids[bone] = id;
            names[bone] = name;
        }
        return new GrnSkeletonIdentityMap(ids, names);
    }

    /// <summary>Resolves each bone to the track carrying the same file-local B00 object ID.</summary>
    /// <param name="clip">The same source file's decoded self-contained clip.</param>
    /// <returns>Track indices in bone order, independent of track order, names and first transforms.</returns>
    /// <exception cref="InvalidDataException">A track is missing, repeated or names an object outside the skeleton map.</exception>
    /// <remarks>Time and auxiliary storage are O(bones + tracks). No cross-file name matching is performed.</remarks>
    internal int[] MatchTracks(GrnClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.Tracks.Count != BoneObjectIds.Count)
            throw new InvalidDataException("The Granny 1 self-contained clip does not supply one track per mapped bone.");
        var indices = new Dictionary<uint, int>(clip.Tracks.Count);
        for (var index = 0; index < clip.Tracks.Count; index++)
            if (!indices.TryAdd(clip.Tracks[index].ObjectId, index))
                throw new InvalidDataException("The Granny 1 clip repeats an animation object reference.");
        var result = new int[BoneObjectIds.Count];
        for (var bone = 0; bone < result.Length; bone++)
            if (!indices.TryGetValue(BoneObjectIds[bone], out result[bone]))
                throw new InvalidDataException("The Granny 1 clip has no track for a mapped bone object.");
        return result;
    }
}
