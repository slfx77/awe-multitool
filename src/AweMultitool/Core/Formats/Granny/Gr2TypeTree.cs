using System.Collections.ObjectModel;

namespace AweMultitool.Core.Formats.Granny;

#pragma warning restore CA1720

/// <summary>
///     Parses Granny's self-describing type records and creates lazy views over typed objects.
/// </summary>
public sealed class Gr2TypeTree
{
    private const int MemberRecordSize = 32;
    private const int MaximumMembersPerType = 65_536;
    private const int MaximumInlineDepth = 256;
    private readonly HashSet<Gr2Address> activeDefinitions = [];
    private readonly Dictionary<Gr2Address, Gr2TypeDefinition> definitions = [];
    private readonly Gr2AnimationReadBudget? animationBudget;

    private readonly object gate = new();

    private Gr2TypeTree(Gr2ExpandedFile file, Gr2AnimationReadBudget? animationBudget = null)
    {
        File = file;
        this.animationBudget = animationBudget;
        RootType = GetTypeDefinition(file.Container.RootTypeDefinition);
        RootObject = CreateObject(file.Container.RootObject, RootType);
    }

    public Gr2ExpandedFile File { get; }

    public Gr2TypeDefinition RootType { get; }

    public Gr2Object RootObject { get; }

    /// <summary>Expands a container and parses its root schema and root object.</summary>
    public static Gr2TypeTree Parse(Gr2Container container)
    {
        return Parse(Gr2ExpandedFile.Expand(container));
    }

    /// <summary>Keeps the allowance with the tree for both root and lazily resolved animation schemas.</summary>
    internal static Gr2TypeTree Parse(Gr2Container container, Gr2AnimationReadBudget? animationBudget) =>
        new(Gr2ExpandedFile.Expand(container), animationBudget);

    /// <summary>Parses the root schema and object of an already-expanded file.</summary>
    public static Gr2TypeTree Parse(Gr2ExpandedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return new Gr2TypeTree(file);
    }

    /// <summary>Returns a schema, parsing and caching it the first time it is requested.</summary>
    public Gr2TypeDefinition GetTypeDefinition(Gr2Address address)
    {
        lock (gate)
        {
            return GetTypeDefinitionCore(address);
        }
    }

    /// <summary>Creates a checked object view using a schema from this tree.</summary>
    public Gr2Object CreateObject(Gr2Address address, Gr2TypeDefinition type)
    {
        ArgumentNullException.ThrowIfNull(type);
        lock (gate)
        {
            var ownedType = GetTypeDefinitionCore(type.Address);
            if (!ReferenceEquals(type, ownedType))
            {
                throw new ArgumentException("The type definition belongs to another file.", nameof(type));
            }

            return new Gr2Object(this, type, address);
        }
    }

    /// <summary>Creates a checked object view after resolving its schema address.</summary>
    public Gr2Object CreateObject(Gr2Address address, Gr2Address typeAddress)
    {
        return CreateObject(address, GetTypeDefinition(typeAddress));
    }

    internal InvalidDataException Invalid(string detail)
    {
        return new InvalidDataException($"{File.Container.Name}: {detail}.");
    }

    private Gr2TypeDefinition GetTypeDefinitionCore(Gr2Address address)
    {
        if (definitions.TryGetValue(address, out var parsed))
        {
            return parsed;
        }

        if (!File.Contains(address, MemberRecordSize))
        {
            throw Invalid($"type definition {address} does not contain a complete record");
        }

        if (activeDefinitions.Count >= MaximumInlineDepth)
        {
            throw Invalid($"inline type nesting exceeds {MaximumInlineDepth} definitions");
        }

        if (!activeDefinitions.Add(address))
        {
            throw Invalid($"inline type definitions form a cycle at {address}");
        }

        try
        {
            var sectionLength = File.Sections[address.Section].Data.Length;
            var availableRecords = (sectionLength - address.Offset) / MemberRecordSize;
            var recordCount = Math.Min(availableRecords, MaximumMembersPerType + 1);
            var initialCapacity = Math.Min(recordCount, 64);
            animationBudget?.ReserveDefinition(initialCapacity);
            var members = new List<Gr2TypeMember>(initialCapacity);
            var objectOffset = 0;
            for (var index = 0; index < recordCount; index++)
            {
                var record = File.Add(address, checked(index * MemberRecordSize));
                var rawType = File.ReadUInt32(record);
                if (rawType > (uint)Gr2MemberType.EmptyReference)
                {
                    throw Invalid($"type record {record} has unknown member id {rawType}");
                }

                var memberType = (Gr2MemberType)rawType;
                if (memberType == Gr2MemberType.End)
                {
                    var result = new Gr2TypeDefinition(
                        address, new ReadOnlyCollection<Gr2TypeMember>(members), objectOffset);
                    definitions.Add(address, result);
                    return result;
                }

                if (index == MaximumMembersPerType)
                {
                    break;
                }

                var nameSlot = File.Add(record, 4);
                var name = animationBudget is null
                    ? File.ReadStringPointer(nameSlot)
                    : animationBudget.ReadMemberName(File, nameSlot);
                var referenceType = HasStaticReferenceType(memberType)
                    ? File.ReadPointer(File.Add(record, 8))
                    : null;
                var arrayWidth = File.ReadInt32(File.Add(record, 12));
                if (arrayWidth < 0)
                {
                    throw Invalid($"type member at {record} has negative array width {arrayWidth}");
                }

                var elementCount = arrayWidth == 0 ? 1 : arrayWidth;
                int unitSize;
                int size;
                try
                {
                    if (memberType == Gr2MemberType.Inline)
                    {
                        var inlineTypeAddress = referenceType ??
                                                throw Invalid($"inline member at {record} has no referenced type");
                        unitSize = GetTypeDefinitionCore(inlineTypeAddress).Size;
                        elementCount = 1;
                        size = unitSize;
                    }
                    else
                    {
                        unitSize = UnitSize(memberType);
                        size = checked(unitSize * elementCount);
                    }

                    var member = new Gr2TypeMember(
                        record,
                        memberType,
                        name,
                        referenceType,
                        arrayWidth,
                        elementCount,
                        objectOffset,
                        unitSize,
                        size,
                        File.ReadUInt32(File.Add(record, 16)),
                        File.ReadUInt32(File.Add(record, 20)),
                        File.ReadUInt32(File.Add(record, 24)),
                        File.ReadUInt32(File.Add(record, 28)));
                    members.Add(member);
                    objectOffset = checked(objectOffset + size);
                }
                catch (OverflowException error)
                {
                    throw Invalid($"type member at {record} has an overflowing layout", error);
                }
            }

            var reason = availableRecords > MaximumMembersPerType
                ? $"exceeds the {MaximumMembersPerType}-member safety limit"
                : "has no complete end record before its section boundary";
            throw Invalid($"type definition {address} {reason}");
        }
        finally
        {
            activeDefinitions.Remove(address);
        }
    }

    private static int UnitSize(Gr2MemberType type)
    {
        return type switch
        {
            Gr2MemberType.Reference => 4,
            Gr2MemberType.ReferenceToArray => 8,
            Gr2MemberType.ArrayOfReferences => 8,
            Gr2MemberType.VariantReference => 8,
            Gr2MemberType.SwitchableType => 8,
            Gr2MemberType.ReferenceToVariantArray => 12,
            Gr2MemberType.String => 4,
            Gr2MemberType.Transform => 68,
            Gr2MemberType.Real32 => 4,
            Gr2MemberType.Int8 => 1,
            Gr2MemberType.UInt8 => 1,
            Gr2MemberType.BinormalInt8 => 1,
            Gr2MemberType.NormalUInt8 => 1,
            Gr2MemberType.Int16 => 2,
            Gr2MemberType.UInt16 => 2,
            Gr2MemberType.BinormalInt16 => 2,
            Gr2MemberType.NormalUInt16 => 2,
            Gr2MemberType.Int32 => 4,
            Gr2MemberType.UInt32 => 4,
            Gr2MemberType.Real16 => 2,
            Gr2MemberType.EmptyReference => 4,
            _ => throw new InvalidOperationException($"Member type {type} has no fixed unit size.")
        };
    }

    private static bool HasStaticReferenceType(Gr2MemberType type)
    {
        return type is Gr2MemberType.Inline or
            Gr2MemberType.Reference or
            Gr2MemberType.ReferenceToArray or
            Gr2MemberType.ArrayOfReferences;
    }

    private InvalidDataException Invalid(string detail, Exception inner)
    {
        return new InvalidDataException($"{File.Container.Name}: {detail}.", inner);
    }
}
