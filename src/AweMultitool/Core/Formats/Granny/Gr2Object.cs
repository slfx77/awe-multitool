using System.Collections;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>A lazy, bounds-checked view of one typed Granny 2 object.</summary>
public sealed class Gr2Object
{
    internal Gr2Object(Gr2TypeTree tree, Gr2TypeDefinition type, Gr2Address address)
    {
        Tree = tree;
        Type = type;
        Address = address;
        if (!tree.File.Contains(address, type.Size))
        {
            throw tree.Invalid(
                $"object {address} with type {type.Address} and size {type.Size} is out of bounds");
        }

        Members = new Gr2ObjectMemberList(this);
    }

    public Gr2TypeTree Tree { get; }

    public Gr2TypeDefinition Type { get; }

    public Gr2Address Address { get; }

    /// <summary>Member views are created only when indexed or enumerated.</summary>
    public IReadOnlyList<Gr2ObjectMember> Members { get; }

    public Gr2ObjectMember this[string name] =>
        new(this, Type[name]);

    private sealed class Gr2ObjectMemberList(Gr2Object owner) : IReadOnlyList<Gr2ObjectMember>
    {
        public int Count => owner.Type.Members.Count;

        public Gr2ObjectMember this[int index] => new(owner, owner.Type.Members[index]);

        public IEnumerator<Gr2ObjectMember> GetEnumerator()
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
    }
}