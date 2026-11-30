// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Creates actual reflected material, map and texture identities with caller-selected graph edges.</summary>
internal sealed class Gr2MaterialTextureFixture
{
    private readonly byte[] _data;
    private readonly List<Gr2Relocation> _relocations = [];
    private readonly int[] _textures;
    private int _nextString;

    /// <summary>Builds source bytes and schemas without decoding texture pixels or substituting mock objects.</summary>
    /// <param name="textures">Each material's direct texture index, or null.</param>
    /// <param name="maps">Each material's source-ordered usage and child-index occurrences.</param>
    internal Gr2MaterialTextureFixture(int?[] textures, (string? Usage, int? Child)[][] maps)
    {
        if (textures.Length != maps.Length || textures.Length == 0) throw new ArgumentException("Material domains must match.");
        var textureCount = textures.Where(static value => value.HasValue).Select(static value => value!.Value)
            .DefaultIfEmpty(-1).Max() + 1;
        var mapsStart = 1024 + textures.Length * 16;
        var textureStart = mapsStart + maps.Sum(static list => list.Length * 8);
        _nextString = textureStart + textureCount * 4;
        var usageBytes = maps.Sum(static list => list.Sum(static entry => (entry.Usage?.Length ?? 0) + 1));
        _data = new byte[checked(_nextString + usageBytes + 1024 + textureCount * 8)];
        _textures = Enumerable.Range(0, textureCount).Select(index => textureStart + index * 4).ToArray();
        Member(0, Gr2MemberType.ReferenceToArray, "Maps", 128);
        Member(32, Gr2MemberType.Reference, "Texture", 256);
        Member(128, Gr2MemberType.String, "Usage");
        Member(160, Gr2MemberType.Reference, "Map", 0);
        Member(256, Gr2MemberType.String, "Name");
        var cursor = mapsStart;
        for (var material = 0; material < textures.Length; material++)
        {
            var address = MaterialAddress(material).Offset;
            Write(address, maps[material].Length);
            if (maps[material].Length > 0) Relocate(address + 4, cursor);
            if (textures[material] is { } texture) Relocate(address + 8, _textures[texture]);
            foreach (var (usage, child) in maps[material])
            {
                if (usage is not null) Relocate(cursor, String(usage));
                if (child is { } target) Relocate(cursor + 4, MaterialAddress(target).Offset);
                cursor += 8;
            }
        }
        foreach (var address in _textures) Relocate(address, String("same"));
        var section = new Gr2Section
        {
            Index = 0,
            Compression = Gr2Compression.None,
            DataOffset = 0,
            DataSize = _data.Length,
            ExpandedDataSize = _data.Length,
            Alignment = 4,
            First16Bit = _data.Length,
            First8Bit = _data.Length,
            RelocationsOffset = 0,
            Relocations = _relocations,
            MarshallingOffset = 0,
            Marshalling = [],
            Data = _data
        };
        Root = Gr2TypeTree.Parse(new Gr2Container
        {
            Name = "material-texture-selection.gr2",
            HeaderSize = 0,
            HeaderFormat = 0,
            Version = 6,
            TotalSize = _data.Length,
            Crc = 0,
            SectionArrayOffset = 0,
            RootTypeDefinition = new Gr2Address(0, 0),
            RootObject = MaterialAddress(0),
            TypeTag = 0x8000000b,
            ExtraTags = [0u, 0u, 0u, 0u],
            Sections = [section]
        }).RootObject;
    }

    /// <summary>Gets the borrowed first material from the real type-tree reader.</summary>
    internal Gr2Object Root { get; }

    /// <summary>Returns a material's exact section-relative identity without using its display name.</summary>
    /// <param name="index">Original material ordinal.</param><returns>The corresponding reflected address.</returns>
    internal static Gr2Address MaterialAddress(int index) => new(0, 1024 + index * 16);

    /// <summary>Returns one distinct texture identity; all fixtures deliberately share the same texture label.</summary>
    /// <param name="index">Original texture ordinal.</param><returns>The corresponding reflected address.</returns>
    internal Gr2Address TextureAddress(int index) => new(0, _textures[index]);

    /// <summary>Introduces a nonzero unrelocated direct texture pointer on a material that originally had none.</summary>
    /// <param name="material">The original untextured material ordinal.</param>
    internal void CorruptTexturePointer(int material) => Write(MaterialAddress(material).Offset + 8, 1);

    /// <summary>Writes one source word in the retained uncompressed section.</summary>
    /// <param name="offset">Section-relative word destination.</param><param name="value">Exact signed word bits.</param>
    private void Write(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(_data.AsSpan(offset), value);

    /// <summary>Retains byte-oriented source text followed by its original zero terminator.</summary>
    /// <param name="value">Latin-1 fixture text.</param><returns>Section-relative byte address before the terminator.</returns>
    private int String(string value)
    {
        var offset = _nextString;
        _nextString += Encoding.Latin1.GetBytes(value, _data.AsSpan(offset)) + 1;
        return offset;
    }

    /// <summary>Supplies the real relocation table instead of relying on a process pointer.</summary>
    /// <param name="offset">Source pointer slot.</param><param name="target">Original target section offset.</param>
    private void Relocate(int offset, int target)
    {
        Write(offset, unchecked((int)0xbaadf00d));
        _relocations.Add(new Gr2Relocation(offset, new Gr2Address(0, target)));
    }

    /// <summary>Writes a complete schema field; the zero-filled following slot terminates each schema.</summary>
    /// <param name="offset">Schema declaration address.</param><param name="type">Stored member kind.</param>
    /// <param name="name">Exact source field name.</param><param name="referencedType">Optional target schema address.</param>
    private void Member(int offset, Gr2MemberType type, string name, int? referencedType = null)
    {
        Write(offset, (int)type);
        Relocate(offset + 4, String(name));
        if (referencedType is { } address) Relocate(offset + 8, address);
    }
}
