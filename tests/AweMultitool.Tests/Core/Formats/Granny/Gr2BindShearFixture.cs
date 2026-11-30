using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Builds reflected model objects with a sheared parent and a translated-animation child, without imported game bytes.</summary>
internal sealed class Gr2BindShearFixture
{
    private readonly byte[] _data = new byte[8192];
    private readonly List<Gr2Relocation> _relocations = [];
    private int _nextString = 4096;

    /// <summary>Creates the actual object-reader input for a triangle attached to Bone_28 below sheared Bone_00.</summary>
    /// <param name="skinned">Whether vertices use a one-influence skin or a rigid bone binding.</param>
    /// <param name="storedInverse">The authored candidate for both bone inverse-world matrices.</param>
    /// <param name="shearedPlacement">Whether the separate model placement also contains shear.</param>
    /// <param name="singularBind">Whether the original parent bind is singular while its historical diagonal remains invertible.</param>
    /// <param name="modelPlacement">Optional exact placement, overriding the legacy shear option.</param>
    /// <param name="placementFlags">Authored model placement component flags, including intentionally suppressed components.</param>
    /// <param name="multipleRoots">Whether Bone_28 is an independent skeleton root instead of a child of Bone_00.</param>
    /// <param name="includeEmptyTextures">Whether the root exposes an authored empty texture array for conversion extraction.</param>
    /// <returns>A parsed reflected model tree accepted by the production builder.</returns>
    internal static Gr2TypeTree Create(bool skinned, Matrix4x4 storedInverse, bool shearedPlacement = false,
        bool singularBind = false, Matrix4x4? modelPlacement = null, uint placementFlags = 7, bool multipleRoots = false,
        bool includeEmptyTextures = false)
    {
        var fixture = new Gr2BindShearFixture();
        fixture.WriteTypes(skinned);
        if (includeEmptyTextures) fixture.Member(32, Gr2MemberType.ArrayOfReferences, "Textures", 96);
        fixture.WriteObjects(skinned, storedInverse, shearedPlacement, singularBind, modelPlacement, placementFlags, multipleRoots);
        return fixture.Parse();
    }

    /// <summary>Writes minimal model, skeleton, mesh, vertex, topology and material schemas.</summary>
    /// <param name="skinned">Whether the vertex schema includes normalized weights and joint indices.</param>
    private void WriteTypes(bool skinned)
    {
        Member(0, Gr2MemberType.ArrayOfReferences, "Models", 96);
        Member(96, Gr2MemberType.String, "Name");
        Member(128, Gr2MemberType.Reference, "Skeleton", 288);
        Member(160, Gr2MemberType.ReferenceToArray, "MeshBindings", 576);
        Member(192, Gr2MemberType.Transform, "InitialPlacement");
        Member(288, Gr2MemberType.String, "Name");
        Member(320, Gr2MemberType.ReferenceToArray, "Bones", 384);
        Member(384, Gr2MemberType.String, "Name");
        Member(416, Gr2MemberType.Int32, "ParentIndex");
        Member(448, Gr2MemberType.Transform, "Transform");
        Member(480, Gr2MemberType.Real32, "InverseWorldTransform", arrayWidth: 16);
        Member(576, Gr2MemberType.Reference, "Mesh", 640);
        Member(640, Gr2MemberType.String, "Name");
        Member(672, Gr2MemberType.Reference, "PrimaryVertexData", 832);
        Member(704, Gr2MemberType.Reference, "PrimaryTopology", 1120);
        Member(736, Gr2MemberType.ReferenceToArray, "MaterialBindings", 1440);
        Member(768, Gr2MemberType.ReferenceToArray, "BoneBindings", 1568);
        Member(832, Gr2MemberType.ReferenceToArray, "Vertices", 896);
        Member(896, Gr2MemberType.Real32, "Position", arrayWidth: 3);
        Member(928, Gr2MemberType.Real32, "Normal", arrayWidth: 3);
        Member(960, Gr2MemberType.Real32, "TextureCoordinates0", arrayWidth: 2);
        if (skinned)
        {
            Member(992, Gr2MemberType.NormalUInt8, "BoneWeights", arrayWidth: 4);
            Member(1024, Gr2MemberType.UInt8, "BoneIndices", arrayWidth: 4);
        }
        Member(1120, Gr2MemberType.ReferenceToArray, "Groups", 1248);
        Member(1152, Gr2MemberType.ReferenceToArray, "Indices16", 1376);
        Member(1184, Gr2MemberType.ReferenceToArray, "Indices", 1376);
        Member(1248, Gr2MemberType.Int32, "MaterialIndex");
        Member(1280, Gr2MemberType.Int32, "TriFirst");
        Member(1312, Gr2MemberType.Int32, "TriCount");
        Member(1376, Gr2MemberType.UInt16, "Index");
        Member(1440, Gr2MemberType.Reference, "Material", 1504);
        Member(1504, Gr2MemberType.String, "Name");
        Member(1568, Gr2MemberType.String, "BoneName");
        // Unoccupied zero records terminate each schema.
    }

    /// <summary>Writes the model, both bones and one authored triangle into nonoverlapping object regions.</summary>
    /// <param name="skinned">Whether to write forty-byte skinned or thirty-two-byte rigid vertex rows.</param>
    /// <param name="storedInverse">The source inverse-world candidate.</param>
    /// <param name="shearedPlacement">Whether placement exercises the explicitly retained compatibility boundary.</param>
    /// <param name="singularBind">Whether the parent's original linear map has dependent rows.</param>
    /// <param name="modelPlacement">Optional exact model placement instead of the default identity or shear.</param>
    /// <param name="placementFlags">Source flags retained independently from the stored component values.</param>
    /// <param name="multipleRoots">Whether both bones have no skeleton parent.</param>
    private void WriteObjects(bool skinned, Matrix4x4 storedInverse, bool shearedPlacement, bool singularBind,
        Matrix4x4? modelPlacement, uint placementFlags, bool multipleRoots)
    {
        Array(2048, 1, 2064);
        Relocate(2064, 2080);
        Relocate(2080, String("bind-shear"));
        Relocate(2084, 2192);
        Array(2088, 1, 2208);
        var placement = modelPlacement ?? Matrix4x4.Identity;
        if (modelPlacement is null && shearedPlacement) placement.M12 = 2;
        Placement(2096, placement, placementFlags);
        Relocate(2192, String("Bone_00"));
        Array(2196, 2, 2272);
        Relocate(2208, 2224);
        Relocate(2224, String("triangle"));
        Relocate(2228, 2560);
        Relocate(2232, 2576);
        Array(2236, 1, 2616);
        Array(2244, 1, 2624);
        for (var bone = 0; bone < 2; bone++)
        {
            var offset = 2272 + bone * 140;
            Relocate(offset, String(bone == 0 ? "Bone_00" : "Bone_28"));
            UInt32(offset + 4, bone == 0 || multipleRoots ? uint.MaxValue : 0);
            Transform(offset + 8, bone == 0);
            if (singularBind && bone == 0) Single(offset + 52, .5f);
            Matrix(offset + 76, storedInverse);
        }
        Array(2560, 3, 2720);
        Array(2576, 1, 2640);
        Array(2584, 3, 2688);
        Relocate(2616, 2632);
        Relocate(2624, String("Bone_28"));
        Relocate(2632, String("plain"));
        UInt32(2648, 1);
        for (var vertex = 0; vertex < 3; vertex++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(_data.AsSpan(2688 + vertex * 2), (ushort)vertex);
            var offset = 2720 + vertex * (skinned ? 40 : 32);
            Single(offset, vertex == 1 ? 1 : 0);
            Single(offset + 4, vertex == 2 ? 1 : 0);
            Single(offset + 20, 1);
            Single(offset + 24, vertex == 1 ? 1 : 0);
            Single(offset + 28, vertex == 2 ? 1 : 0);
            if (skinned) _data[offset + 32] = 255;
        }
    }

    /// <summary>Parses the same expanded-section object representation used by existing type-tree fixtures.</summary>
    /// <returns>The owned production type tree.</returns>
    private Gr2TypeTree Parse() => Gr2TypeTree.Parse(new Gr2Container
    {
        Name = "bind-shear.gr2",
        HeaderSize = 0,
        HeaderFormat = 0,
        Version = 6,
        TotalSize = _data.Length,
        Crc = 0,
        SectionArrayOffset = 0,
        RootTypeDefinition = new Gr2Address(0, 0),
        RootObject = new Gr2Address(0, 2048),
        TypeTag = 0x8000000b,
        ExtraTags = [0u, 0u, 0u, 0u],
        Sections = [new Gr2Section
        {
            Index = 0, Compression = Gr2Compression.None, DataOffset = 0, DataSize = _data.Length,
            ExpandedDataSize = _data.Length, Alignment = 4, First16Bit = _data.Length, First8Bit = _data.Length,
            RelocationsOffset = 0, Relocations = _relocations, MarshallingOffset = 0, Marshalling = [], Data = _data
        }]
    });

    /// <summary>Writes a packed reflected member with relocated schema and name pointers.</summary>
    /// <param name="offset">The section-relative member record.</param>
    /// <param name="type">The Granny field type.</param>
    /// <param name="name">The source field label.</param>
    /// <param name="referenceType">An optional referenced schema address.</param>
    /// <param name="arrayWidth">The scalar array width, or zero for one value.</param>
    private void Member(int offset, Gr2MemberType type, string name, int? referenceType = null, int arrayWidth = 0)
    {
        UInt32(offset, (uint)type);
        Relocate(offset + 4, String(name));
        if (referenceType is { } target) Relocate(offset + 8, target);
        UInt32(offset + 12, (uint)arrayWidth);
    }

    /// <summary>Writes an array count and its relocated data address.</summary>
    /// <param name="offset">The object field offset.</param>
    /// <param name="count">The declared number of elements.</param>
    /// <param name="target">The first element or reference-slot address.</param>
    private void Array(int offset, uint count, int target)
    {
        UInt32(offset, count);
        Relocate(offset + 4, target);
    }

    /// <summary>Writes an identity transform with an optional exact off-diagonal scale/shear coefficient.</summary>
    /// <param name="offset">The start of the sixty-eight-byte transform.</param>
    /// <param name="sheared">Whether X contributes twice its value to Y.</param>
    private void Transform(int offset, bool sheared)
    {
        UInt32(offset, 7);
        Single(offset + 28, 1);
        Single(offset + 32, 1);
        Single(offset + 36, sheared ? 2 : 0);
        Single(offset + 48, 1);
        Single(offset + 64, 1);
    }

    /// <summary>Stores an exact affine matrix using translation, identity orientation and all nine scale/shear values.</summary>
    /// <param name="offset">The beginning of the sixty-eight-byte transform.</param>
    /// <param name="matrix">The authored placement without decomposition.</param>
    /// <param name="flags">The active-component mask, retained even when stored values are suppressed.</param>
    private void Placement(int offset, Matrix4x4 matrix, uint flags)
    {
        UInt32(offset, flags);
        Single(offset + 4, matrix.M41);
        Single(offset + 8, matrix.M42);
        Single(offset + 12, matrix.M43);
        Single(offset + 28, 1);
        ReadOnlySpan<float> linear = [matrix.M11, matrix.M12, matrix.M13,
            matrix.M21, matrix.M22, matrix.M23, matrix.M31, matrix.M32, matrix.M33];
        for (var index = 0; index < linear.Length; index++) Single(offset + 32 + index * 4, linear[index]);
    }

    /// <summary>Writes all sixteen authored inverse components in Granny's row-vector order.</summary>
    /// <param name="offset">The first matrix byte.</param>
    /// <param name="matrix">The unchanged authored matrix.</param>
    private void Matrix(int offset, Matrix4x4 matrix)
    {
        ReadOnlySpan<float> values = [matrix.M11, matrix.M12, matrix.M13, matrix.M14,
            matrix.M21, matrix.M22, matrix.M23, matrix.M24, matrix.M31, matrix.M32, matrix.M33, matrix.M34,
            matrix.M41, matrix.M42, matrix.M43, matrix.M44];
        for (var index = 0; index < values.Length; index++) Single(offset + index * 4, values[index]);
    }

    /// <summary>Appends one null-terminated fixture-owned name.</summary>
    /// <param name="value">The ASCII field or object label.</param>
    /// <returns>The new string's section-relative address.</returns>
    private int String(string value)
    {
        var offset = _nextString;
        _nextString += Encoding.ASCII.GetBytes(value, _data.AsSpan(offset)) + 1;
        return offset;
    }

    /// <summary>Records a pointer relocation independently of its deliberately unusable process-address marker.</summary>
    /// <param name="source">The pointer slot offset.</param>
    /// <param name="target">The referenced section offset.</param>
    private void Relocate(int source, int target)
    {
        UInt32(source, 0xbaadf00d);
        _relocations.Add(new Gr2Relocation(source, new Gr2Address(0, target)));
    }

    /// <summary>Writes one count, scalar integer or pointer marker.</summary>
    /// <param name="offset">The destination offset.</param>
    /// <param name="value">The unchanged unsigned value.</param>
    private void UInt32(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(_data.AsSpan(offset), value);

    /// <summary>Writes one authored float without conversion or projection.</summary>
    /// <param name="offset">The destination offset.</param>
    /// <param name="value">The exact single-precision value.</param>
    private void Single(int offset, float value) => BinaryPrimitives.WriteSingleLittleEndian(_data.AsSpan(offset), value);
}
