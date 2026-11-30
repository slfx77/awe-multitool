// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Snapshots reflected material fields without interpreting game-specific render state.</summary>
/// <remarks>Objects use both schema and data addresses as identity. Breadth-first traversal bounds cycles,
/// reference fan-out, scalar storage and decoded strings before retaining them. Texture references remain
/// explicit boundaries; the existing texture inspector owns image constituents and their pixel bytes.</remarks>
internal sealed class Gr2MaterialGraph
{
    internal const int MaximumObjects = 256;
    internal const int MaximumValues = 8192;
    internal const int MaximumStringBytes = 65_536;
    private readonly Dictionary<(Gr2Address Address, Gr2Address Type), int> _identities = [];
    private readonly List<Gr2Object> _pending = [];
    private readonly CancellationToken _token;
    private int _values;
    private int _stringBytes;

    /// <summary>Creates a transient collector for one material and its reachable non-texture properties.</summary>
    private Gr2MaterialGraph(CancellationToken token) => _token = token;

    /// <summary>Copies ordered fields, reference identities and original scalar bytes into owned metadata.</summary>
    /// <param name="root">Borrowed original material, including its Maps and ExtendedData.</param>
    /// <param name="token">Cancellation checked before traversal and each retained value.</param>
    /// <returns>A flat graph with stable object ordinals; names never serve as identity.</returns>
    /// <exception cref="NotSupportedException">A graph budget or an unverified member layout is encountered.</exception>
    /// <exception cref="InvalidDataException">A referenced value or pointer is malformed.</exception>
    internal static JsonObject Read(Gr2Object root, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(root);
        token.ThrowIfCancellationRequested();
        var collector = new Gr2MaterialGraph(token);
        collector.Reference(root, false);
        var objects = new JsonArray();
        for (var index = 0; index < collector._pending.Count; index++)
            objects.Add(collector.Object(collector._pending[index], index));
        token.ThrowIfCancellationRequested();
        return new JsonObject
        {
            ["schemaVersion"] = 1,
            ["rootObject"] = 0,
            ["objects"] = objects,
            ["interpretation"] = "Original reflected material fields; no game render-state interpretation. Texture payloads are outside this graph."
        };
    }

    /// <summary>Retains one object's ordered declarations and values without collapsing duplicate member names.</summary>
    private JsonObject Object(Gr2Object source, int ordinal)
    {
        ReserveValues(source.Members.Count);
        var members = new JsonArray();
        for (var index = 0; index < source.Members.Count; index++)
        {
            _token.ThrowIfCancellationRequested();
            var member = source.Members[index];
            var definition = member.Definition;
            ReserveText(definition.Name?.Length ?? 0);
            ReserveValues(definition.ElementCount);
            var values = new JsonArray();
            for (var element = 0; element < definition.ElementCount; element++)
                values.Add(Value(member, element));
            members.Add(new JsonObject
            {
                ["ordinal"] = index,
                ["name"] = definition.Name,
                ["type"] = (int)definition.Type,
                ["typeName"] = definition.Type.ToString(),
                ["definitionAddress"] = Address(definition.DefinitionAddress),
                ["address"] = Address(member.Address),
                ["referenceTypeAddress"] = definition.ReferenceType is { } type ? Address(type) : null,
                ["arrayWidth"] = definition.ArrayWidth,
                ["elementCount"] = definition.ElementCount,
                ["unitSize"] = definition.UnitSize,
                ["extra0"] = definition.Extra0,
                ["extra1"] = definition.Extra1,
                ["extra2"] = definition.Extra2,
                ["scratch"] = definition.Scratch,
                ["values"] = values
            });
        }
        return new JsonObject
        {
            ["objectOrdinal"] = ordinal,
            ["address"] = Address(source.Address),
            ["typeAddress"] = Address(source.Type.Address),
            ["members"] = members
        };
    }

    /// <summary>Copies one fixed-width element, preserving each array occurrence and exact scalar bytes.</summary>
    private JsonNode? Value(Gr2ObjectMember member, int index)
    {
        _token.ThrowIfCancellationRequested();
        var texture = string.Equals(member.Definition.Name, "Texture", StringComparison.Ordinal);
        switch (member.Definition.Type)
        {
            case Gr2MemberType.Inline:
            case Gr2MemberType.Reference:
            case Gr2MemberType.VariantReference:
            case Gr2MemberType.EmptyReference:
                return Reference(member.ReadObject(index), texture);
            case Gr2MemberType.ReferenceToArray:
            case Gr2MemberType.ArrayOfReferences:
            case Gr2MemberType.ReferenceToVariantArray:
                var source = member.ReadObjects(index);
                ReserveValues(source.Count);
                var values = new JsonArray();
                for (var item = 0; item < source.Count; item++)
                    values.Add(Reference(source[item], texture));
                return values;
            case Gr2MemberType.String:
                return String(member, index);
            case Gr2MemberType.SwitchableType:
            case Gr2MemberType.End:
                throw new NotSupportedException("Granny material inspection requires a verified member layout.");
            default:
                return Scalar(member, index);
        }
    }

    /// <summary>Records null, shared and cyclic references, or an explicit texture boundary without traversing pixel arrays.</summary>
    private JsonObject? Reference(Gr2Object? source, bool texture)
    {
        _token.ThrowIfCancellationRequested();
        if (source is null) return null;
        if (texture && IsTexture(source))
            return new JsonObject
            {
                ["address"] = Address(source.Address),
                ["typeAddress"] = Address(source.Type.Address),
                ["retention"] = "texture-reference",
                ["payloadRetention"] = "outside-material-graph"
            };
        var key = (source.Address, source.Type.Address);
        if (!_identities.TryGetValue(key, out var ordinal))
        {
            if (_pending.Count >= MaximumObjects)
                throw new NotSupportedException("Granny material graph exceeds 256 objects.");
            ordinal = _pending.Count;
            _identities.Add(key, ordinal);
            _pending.Add(source);
        }
        return new JsonObject { ["objectOrdinal"] = ordinal };
    }

    /// <summary>Recognizes the original texture descriptor layout so unrelated properties named Texture remain inspectable.</summary>
    private static bool IsTexture(Gr2Object source) =>
        HasField(source, "FromFileName", Gr2MemberType.String) &&
        HasField(source, "Width", Gr2MemberType.Int32) &&
        HasField(source, "Height", Gr2MemberType.Int32) &&
        HasField(source, "Encoding", Gr2MemberType.Int32) &&
        HasField(source, "Images", Gr2MemberType.ReferenceToArray);

    /// <summary>Matches a single-width declared field without interpreting or allocating its pointed-to data.</summary>
    private static bool HasField(Gr2Object source, string name, Gr2MemberType type) =>
        source.Type.Members.Any(member => member.Name == name && member.Type == type && member.ElementCount == 1);

    /// <summary>Bounds a Windows-1252 string before decoding, retaining null and pointer identity separately.</summary>
    private JsonObject String(Gr2ObjectMember member, int index)
    {
        var file = member.Owner.Tree.File;
        var slot = file.Add(member.Address, checked(index * member.Definition.UnitSize));
        if (file.ReadPointer(slot) is not { } address)
            return new JsonObject { ["address"] = null, ["value"] = null };
        var remaining = file.Sections[address.Section].Data.Span[address.Offset..];
        var allowance = MaximumStringBytes - _stringBytes;
        var length = remaining[..Math.Min(remaining.Length, allowance + 1)].IndexOf((byte)0);
        if (length < 0)
        {
            if (remaining.Length > allowance)
                throw new NotSupportedException("Granny material graph exceeds 65,536 string bytes.");
            throw new InvalidDataException("Granny material string has no terminator in its section.");
        }
        ReserveText(length);
        return new JsonObject { ["address"] = Address(address), ["value"] = file.ReadString(address) };
    }

    /// <summary>Copies original little-endian bits, adding a readable value only when the scalar has a finite JSON representation.</summary>
    private static JsonObject Scalar(Gr2ObjectMember member, int index)
    {
        var file = member.Owner.Tree.File;
        var address = file.Add(member.Address, checked(index * member.Definition.UnitSize));
        var bytes = file.Slice(address, member.Definition.UnitSize).Span;
        JsonNode? value = member.Definition.Type switch
        {
            Gr2MemberType.Int8 or Gr2MemberType.BinormalInt8 => JsonValue.Create((int)file.ReadInt8(address)),
            Gr2MemberType.UInt8 or Gr2MemberType.NormalUInt8 => JsonValue.Create((int)file.ReadUInt8(address)),
            Gr2MemberType.Int16 or Gr2MemberType.BinormalInt16 => JsonValue.Create((int)file.ReadInt16(address)),
            Gr2MemberType.UInt16 or Gr2MemberType.NormalUInt16 => JsonValue.Create((int)file.ReadUInt16(address)),
            Gr2MemberType.Int32 => JsonValue.Create(file.ReadInt32(address)),
            Gr2MemberType.UInt32 => JsonValue.Create(file.ReadUInt32(address)),
            Gr2MemberType.Real32 => Finite(file.ReadSingle(address)),
            Gr2MemberType.Real16 => Finite((float)file.ReadHalf(address)),
            Gr2MemberType.Transform => null,
            _ => throw new NotSupportedException("Granny material inspection encountered an unknown scalar layout.")
        };
        return new JsonObject { ["rawBytes"] = Convert.ToHexString(bytes), ["value"] = value };
    }

    /// <summary>Leaves non-finite values represented by their original bytes rather than invalid JSON numbers.</summary>
    private static JsonValue? Finite(float value) => float.IsFinite(value) ? JsonValue.Create(value) : null;

    /// <summary>Admits declaration rows and value occurrences before enumerating or allocating them.</summary>
    private void ReserveValues(int count)
    {
        _token.ThrowIfCancellationRequested();
        if (count < 0 || count > MaximumValues - _values)
            throw new NotSupportedException("Granny material graph exceeds 8,192 member/value entries.");
        _values += count;
    }

    /// <summary>Charges retained decoded strings and member names to the same aggregate allowance.</summary>
    private void ReserveText(int count)
    {
        if (count > MaximumStringBytes - _stringBytes)
            throw new NotSupportedException("Granny material graph exceeds 65,536 string bytes.");
        _stringBytes += count;
    }

    /// <summary>Copies a section-local identity without exposing a process address.</summary>
    private static JsonObject Address(Gr2Address value) => new() { ["section"] = value.Section, ["offset"] = value.Offset };
}
