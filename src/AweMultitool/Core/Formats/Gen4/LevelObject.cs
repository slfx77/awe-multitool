using System.Globalization;
using System.Numerics;

namespace AweMultitool.Core.Formats.Gen4;

/// <summary>One entity in a generation-4 level file.</summary>
public sealed class LevelObject
{
    /// <summary>The four-character code, read the way it was authored (it is reversed on disc).</summary>
    public required string Code { get; init; }

    /// <summary>
    ///     The full C++ inheritance chain the engine wrote, e.g.
    ///     <c>CGAMEOBJECT_C3DOBJECT_C3DANIMATEDOBJECT_C3DEVENTANIMATED_C3DAI</c>. Its prefix, not the
    ///     four-character code, is what sizes the class tail.
    /// </summary>
    public required string ClassName { get; init; }

    /// <summary>The instance name, e.g. <c>spongebob</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Where this object begins in the file.</summary>
    public required int Offset { get; init; }

    /// <summary>The bytes of the class tail after the property list.</summary>
    public required int TailLength { get; init; }

    /// <summary>The animation count read from a <c>C3DOBJECT</c> tail, otherwise zero.</summary>
    public int AnimCount { get; init; }

    /// <summary>The properties in the order they were written, duplicates and all.</summary>
    public required IReadOnlyList<Gen4Property> Properties { get; init; }

    /// <summary>
    ///     The value of a property, matched without regard to case, resolving duplicates last-wins.
    /// </summary>
    public string? Value(string key)
    {
        for (var i = Properties.Count - 1; i >= 0; i--)
        {
            if (string.Equals(Properties[i].Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return Properties[i].Value;
            }
        }

        return null;
    }

    /// <summary>
    ///     Reads the comma-separated <c>POSITION</c> property as the engine's world X/Y/Z vector.
    /// </summary>
    public bool TryGetPosition(out Vector3 position)
    {
        position = default;
        var value = Value("POSITION");
        if (value is null)
        {
            return false;
        }

        var components = value.Split(',', StringSplitOptions.TrimEntries);
        if (components.Length != 3 ||
            !float.TryParse(components[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
            !float.TryParse(components[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
            !float.TryParse(components[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ||
            !float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
        {
            return false;
        }

        position = new Vector3(x, y, z);
        return true;
    }
}