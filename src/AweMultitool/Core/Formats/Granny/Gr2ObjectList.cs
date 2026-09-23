using System.Collections;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>
///     A lazy view of either contiguous typed objects or a table of relocated object pointers.
/// </summary>
public sealed class Gr2ObjectList : IReadOnlyList<Gr2Object?>
{
    private readonly Gr2TypeTree tree;

    internal Gr2ObjectList(
        Gr2TypeTree tree,
        Gr2TypeDefinition? elementType,
        int count,
        Gr2Address? data,
        bool pointers)
    {
        this.tree = tree;
        ElementType = elementType;
        DataAddress = data;
        IsPointerArray = pointers;
        Count = count;

        try
        {
            if (count > 0 && elementType is null)
            {
                throw tree.Invalid($"non-empty array at {data} has no element type");
            }

            if (count > 0 && data is null)
            {
                throw tree.Invalid($"non-empty array of {count} objects has no data");
            }

            if (count > 0 && !pointers && elementType!.Size == 0)
            {
                throw tree.Invalid(
                    $"non-empty array at {data} has zero-sized element type {elementType.Address}");
            }

            StorageByteCount = checked(count * (pointers ? 4 : elementType?.Size ?? 0));
        }
        catch (OverflowException error)
        {
            throw new InvalidDataException(
                $"{tree.File.Container.Name}: array at {data} has an overflowing byte size.", error);
        }

        if (data is { } address && !tree.File.Contains(address, StorageByteCount))
        {
            throw tree.Invalid(
                $"array at {data} occupies {StorageByteCount} out-of-bounds bytes");
        }
    }

    /// <summary>The schema of each object, or null only for a completely null variant array.</summary>
    public Gr2TypeDefinition? ElementType { get; }

    /// <summary>The start of contiguous objects or pointer slots; null is valid for an empty array.</summary>
    public Gr2Address? DataAddress { get; }

    public bool IsPointerArray { get; }

    public int StorageByteCount { get; }

    public int Count { get; }

    public Gr2Object? this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            var elementType = ElementType ??
                              throw tree.Invalid("a non-empty array has no element type");
            var data = DataAddress ?? throw tree.Invalid("a non-empty array has no data");
            var stride = IsPointerArray ? 4 : elementType.Size;
            var elementAddress = tree.File.Add(data, checked(index * stride));
            if (IsPointerArray)
            {
                var target = tree.File.ReadPointer(elementAddress);
                return target is { } address ? tree.CreateObject(address, elementType) : null;
            }

            return tree.CreateObject(elementAddress, elementType);
        }
    }

    public IEnumerator<Gr2Object?> GetEnumerator()
    {
        for (var index = 0; index < Count; index++)
        {
            yield return this[index];
        }
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    /// <summary>
    ///     Returns checked contiguous object storage without allocating per-element views. Pointer
    ///     arrays deliberately reject this operation because their slots still require relocation.
    /// </summary>
    public ReadOnlyMemory<byte> ReadRaw()
    {
        if (IsPointerArray)
        {
            throw new InvalidOperationException(
                "A pointer array has no contiguous object storage; enumerate its relocated entries.");
        }

        return StorageByteCount == 0
            ? ReadOnlyMemory<byte>.Empty
            : tree.File.Slice(DataAddress!.Value, StorageByteCount);
    }
}