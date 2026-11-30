namespace AweMultitool.Core.Formats.Granny;

/// <summary>A typed view of one member within a <see cref="Gr2Object" />.</summary>
public sealed class Gr2ObjectMember
{
    internal Gr2ObjectMember(Gr2Object owner, Gr2TypeMember definition)
    {
        Owner = owner;
        Definition = definition;
        Address = owner.Tree.File.Add(owner.Address, definition.ObjectOffset);
    }

    public Gr2Object Owner { get; }

    public Gr2TypeMember Definition { get; }

    public Gr2Address Address { get; }

    public ReadOnlyMemory<byte> ReadRaw()
    {
        return Owner.Tree.File.Slice(Address, Definition.Size);
    }

    public byte ReadUInt8(int index = 0)
    {
        RequireType(Gr2MemberType.UInt8, Gr2MemberType.NormalUInt8);
        return Owner.Tree.File.ReadUInt8(ElementAddress(index));
    }

    public sbyte ReadInt8(int index = 0)
    {
        RequireType(Gr2MemberType.Int8, Gr2MemberType.BinormalInt8);
        return Owner.Tree.File.ReadInt8(ElementAddress(index));
    }

    public ushort ReadUInt16(int index = 0)
    {
        RequireType(Gr2MemberType.UInt16, Gr2MemberType.NormalUInt16);
        return Owner.Tree.File.ReadUInt16(ElementAddress(index));
    }

    public short ReadInt16(int index = 0)
    {
        RequireType(Gr2MemberType.Int16, Gr2MemberType.BinormalInt16);
        return Owner.Tree.File.ReadInt16(ElementAddress(index));
    }

    public uint ReadUInt32(int index = 0)
    {
        RequireType(Gr2MemberType.UInt32);
        return Owner.Tree.File.ReadUInt32(ElementAddress(index));
    }

    public int ReadInt32(int index = 0)
    {
        RequireType(Gr2MemberType.Int32);
        return Owner.Tree.File.ReadInt32(ElementAddress(index));
    }

    public float ReadSingle(int index = 0)
    {
        RequireType(Gr2MemberType.Real32);
        return Owner.Tree.File.ReadSingle(ElementAddress(index));
    }

    public Half ReadHalf(int index = 0)
    {
        RequireType(Gr2MemberType.Real16);
        return Owner.Tree.File.ReadHalf(ElementAddress(index));
    }

    public string? ReadString(int index = 0)
    {
        RequireType(Gr2MemberType.String);
        return Owner.Tree.File.ReadStringPointer(ElementAddress(index));
    }

    /// <summary>Reads an inline, static, or variant object reference.</summary>
    public Gr2Object? ReadObject(int index = 0)
    {
        var file = Owner.Tree.File;
        var slot = ElementAddress(index);
        switch (Definition.Type)
        {
            case Gr2MemberType.Inline:
                return Owner.Tree.CreateObject(slot, RequireReferenceType());
            case Gr2MemberType.Reference:
                {
                    var target = file.ReadPointer(slot);
                    return target is { } address
                        ? Owner.Tree.CreateObject(address, RequireReferenceType())
                        : null;
                }
            case Gr2MemberType.VariantReference:
                return ReadVariantObject(slot);
            case Gr2MemberType.EmptyReference:
                if (file.ReadPointer(slot) is not null)
                {
                    throw Owner.Tree.Invalid(
                        $"empty reference member at {slot} targets an object without a schema");
                }

                return null;
            case Gr2MemberType.SwitchableType:
                throw new NotSupportedException(
                    "Legacy Granny switchable-type members do not have a verified object layout.");
            default:
                throw WrongAccessor("an object");
        }
    }

    /// <summary>Reads a direct array, pointer array, or variant array without materializing it.</summary>
    public Gr2ObjectList ReadObjects(int index = 0)
    {
        var slot = ElementAddress(index);
        return Definition.Type switch
        {
            Gr2MemberType.ReferenceToArray => ReadStaticArray(slot, false),
            Gr2MemberType.ArrayOfReferences => ReadStaticArray(slot, true),
            Gr2MemberType.ReferenceToVariantArray => ReadVariantArray(slot),
            _ => throw WrongAccessor("an object array")
        };
    }

    private Gr2ObjectList ReadStaticArray(Gr2Address slot, bool pointers)
    {
        var count = Owner.Tree.File.ReadInt32(slot);
        var elementType = RequireReferenceType();

        // Granny ignores the pointer half of an empty array. Real files retain stale native values
        // there without relocation records, so trying to interpret that slot as a file pointer is
        // both unnecessary and wrong.
        return count == 0
            ? new Gr2ObjectList(Owner.Tree, elementType, count, null, pointers)
            : CreateArray(
                count,
                Owner.Tree.File.ReadPointer(Owner.Tree.File.Add(slot, 4)),
                elementType,
                pointers,
                slot);
    }

    private Gr2Object? ReadVariantObject(Gr2Address slot)
    {
        var file = Owner.Tree.File;
        var typeAddress = file.ReadPointer(slot);
        var objectAddress = file.ReadPointer(file.Add(slot, 4));
        if (typeAddress is null && objectAddress is null)
        {
            return null;
        }

        if (typeAddress is null || objectAddress is null)
        {
            throw Owner.Tree.Invalid($"variant reference at {slot} has only one of type and object");
        }

        return Owner.Tree.CreateObject(objectAddress.Value, typeAddress.Value);
    }

    private Gr2ObjectList ReadVariantArray(Gr2Address slot)
    {
        var file = Owner.Tree.File;
        var count = file.ReadInt32(file.Add(slot, 4));
        if (count == 0)
        {
            // As with static arrays, neither pointer slot is live when the count is zero.
            return new Gr2ObjectList(
                Owner.Tree, null, count, null, false);
        }

        var typeAddress = file.ReadPointer(slot);
        var dataAddress = file.ReadPointer(file.Add(slot, 8));
        if (typeAddress is null)
        {
            throw Owner.Tree.Invalid($"variant array at {slot} has no element type");
        }

        return CreateArray(
            count,
            dataAddress,
            Owner.Tree.GetTypeDefinition(typeAddress.Value),
            false,
            slot);
    }

    private Gr2ObjectList CreateArray(
        int count,
        Gr2Address? data,
        Gr2TypeDefinition elementType,
        bool pointers,
        Gr2Address slot)
    {
        if (count < 0)
        {
            throw Owner.Tree.Invalid($"object array at {slot} has negative count {count}");
        }

        if (count == 0)
        {
            return new Gr2ObjectList(Owner.Tree, elementType, count, data, pointers);
        }

        if (data is null)
        {
            throw Owner.Tree.Invalid($"object array at {slot} has {count} elements but no data");
        }

        return new Gr2ObjectList(Owner.Tree, elementType, count, data, pointers);
    }

    private Gr2TypeDefinition RequireReferenceType()
    {
        if (Definition.ReferenceType is not { } address)
        {
            throw Owner.Tree.Invalid(
                $"{Definition.Type} member at {Definition.DefinitionAddress} has no referenced type");
        }

        return Owner.Tree.GetTypeDefinition(address);
    }

    private Gr2Address ElementAddress(int index)
    {
        if ((uint)index >= (uint)Definition.ElementCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return Owner.Tree.File.Add(Address, checked(index * Definition.UnitSize));
    }

    private void RequireType(params Gr2MemberType[] expected)
    {
        if (!expected.Contains(Definition.Type))
        {
            throw WrongAccessor(string.Join(" or ", expected));
        }
    }

    private InvalidOperationException WrongAccessor(string expected)
    {
        return new InvalidOperationException($"Member '{Definition.Name}' is {Definition.Type}, not {expected}.");
    }
}