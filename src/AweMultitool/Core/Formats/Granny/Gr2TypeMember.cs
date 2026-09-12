namespace AweMultitool.Core.Formats.Granny;

/// <summary>One non-terminating record from a Granny 2 type definition.</summary>
public sealed class Gr2TypeMember
{
    internal Gr2TypeMember(
        Gr2Address definitionAddress,
        Gr2MemberType type,
        string? name,
        Gr2Address? referenceType,
        int arrayWidth,
        int elementCount,
        int objectOffset,
        int unitSize,
        int size,
        uint extra0,
        uint extra1,
        uint extra2,
        uint scratch)
    {
        DefinitionAddress = definitionAddress;
        Type = type;
        Name = name;
        ReferenceType = referenceType;
        ArrayWidth = arrayWidth;
        ElementCount = elementCount;
        ObjectOffset = objectOffset;
        UnitSize = unitSize;
        Size = size;
        Extra0 = extra0;
        Extra1 = extra1;
        Extra2 = extra2;
        Scratch = scratch;
    }

    public Gr2Address DefinitionAddress { get; }

    public Gr2MemberType Type { get; }

    public string? Name { get; }

    /// <summary>The referenced schema, when this member has one.</summary>
    public Gr2Address? ReferenceType { get; }

    /// <summary>The width stored in the type record. Zero means one element.</summary>
    public int ArrayWidth { get; }

    /// <summary>The number of fixed-width elements occupying the object.</summary>
    public int ElementCount { get; }

    public int ObjectOffset { get; }

    public int UnitSize { get; }

    public int Size { get; }

    public uint Extra0 { get; }

    public uint Extra1 { get; }

    public uint Extra2 { get; }

    /// <summary>
    ///     The record's final word. Granny uses it as temporary traversal scratch rather than schema
    ///     data; it is retained only so inspection does not discard file metadata.
    /// </summary>
    public uint Scratch { get; }
}