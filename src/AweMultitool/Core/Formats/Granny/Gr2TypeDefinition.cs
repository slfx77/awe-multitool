namespace AweMultitool.Core.Formats.Granny;

/// <summary>A parsed Granny 2 schema and the packed size of one object using that schema.</summary>
public sealed class Gr2TypeDefinition
{
    internal Gr2TypeDefinition(
        Gr2Address address, IReadOnlyList<Gr2TypeMember> members, int size)
    {
        Address = address;
        Members = members;
        Size = size;
    }

    public Gr2Address Address { get; }

    public IReadOnlyList<Gr2TypeMember> Members { get; }

    public int Size { get; }

    public Gr2TypeMember this[string name] =>
        Members.FirstOrDefault(member => string.Equals(member.Name, name, StringComparison.Ordinal))
        ?? throw new KeyNotFoundException($"The type at {Address} has no member named '{name}'.");
}