using System.Numerics;

namespace AweMultitool.Core.Formats.Level;

/// <summary>One placed entity: a four-character class code plus its designer-set properties.</summary>
public sealed class GamObject
{
    private readonly Dictionary<string, GamProperty> _byName;

    internal GamObject(
        string classCode, IReadOnlyList<GamProperty> properties, uint checksum, bool checksumValid)
    {
        ClassCode = classCode;
        Properties = properties;
        Checksum = checksum;
        IsChecksumValid = checksumValid;

        _byName = new Dictionary<string, GamProperty>(properties.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var property in properties)
        {
            // Duplicates are not expected, but a repeat must not throw: first occurrence wins.
            _byName.TryAdd(property.Name, property);
        }
    }

    /// <summary>Engine class, e.g. <c>3TRE</c> for a tree or <c>3PIC</c> for a pickup.</summary>
    public string ClassCode { get; }

    public IReadOnlyList<GamProperty> Properties { get; }

    /// <summary>
    ///     The word closing every object record: a 32-bit wrapping sum of the raw big-endian value of
    ///     every <see cref="GamValueKind.Flags" />, <see cref="GamValueKind.Real" />,
    ///     <see cref="GamValueKind.Enumeration" /> and <see cref="GamValueKind.Word" /> property. The
    ///     engine verifies it on load (<c>0x473e5c</c>) and logs a cheat warning on mismatch.
    /// </summary>
    public uint Checksum { get; }

    /// <summary>Whether <see cref="Checksum" /> matches the recomputed sum. True corpus-wide.</summary>
    public bool IsChecksumValid { get; }

    /// <summary>The designer's name for this instance, e.g. <c>JIM1</c> or <c>C3DTREE</c>.</summary>
    public string Tag => GetText("ObjectTag") ?? ClassCode;

    public Vector3 Position => new(
        GetReal("PositionX") ?? 0f, GetReal("PositionY") ?? 0f, GetReal("PositionZ") ?? 0f);

    /// <summary>Euler rotation in degrees, in the engine's axes.</summary>
    public Vector3 RotationDegrees => new(
        GetReal("RotationX") ?? 0f, GetReal("RotationY") ?? 0f, GetReal("RotationZ") ?? 0f);

    public GamProperty? Get(string name)
    {
        return _byName.GetValueOrDefault(name);
    }

    public string? GetText(string name)
    {
        return Get(name)?.Text;
    }

    public float? GetReal(string name)
    {
        return Get(name)?.Real;
    }

    public int? GetWord(string name)
    {
        return Get(name)?.Word;
    }
}