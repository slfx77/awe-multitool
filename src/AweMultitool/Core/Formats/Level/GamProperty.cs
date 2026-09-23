using System.Globalization;
using System.Text;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Level;

/// <summary>One name/value pair inside a <see cref="GamObject" />.</summary>
public sealed class GamProperty
{
    public required string Name { get; init; }

    public required GamValueKind Kind { get; init; }

    /// <summary>Raw payload, excluding the string length prefix.</summary>
    public required byte[] Raw { get; init; }

    /// <summary>Decoded text for <see cref="GamValueKind.Text" />, otherwise <see langword="null" />.</summary>
    public string? Text { get; init; }

    public float? Real => Kind == GamValueKind.Real && Raw.Length >= 4 ? BigEndian.F32(Raw, 0) : null;

    public int? Word =>
        Kind is GamValueKind.Word or GamValueKind.Enumeration && Raw.Length >= 4
            ? BigEndian.I32(Raw, 0)
            : null;

    /// <summary>
    ///     Whether a word looks like a four-character code rather than a number.
    /// </summary>
    /// <remarks>
    ///     The format does not distinguish them, so this is a heuristic: four printable ASCII bytes.
    ///     It is right for <c>ObjectID</c> and for the small integers everything else stores, since a
    ///     value in the printable range would have to exceed 500 million to be confused.
    /// </remarks>
    public bool IsCode => Kind is GamValueKind.Word or GamValueKind.Enumeration && IsFourCharacterCode(Raw);

    /// <summary>A printable rendering of the value, used by the CLI and by JSON export.</summary>
    public string Display()
    {
        switch (Kind)
        {
            case GamValueKind.Text:
                return Text ?? "";
            case GamValueKind.Real:
                return (Real ?? 0f).ToString("0.###", CultureInfo.InvariantCulture);
            case GamValueKind.Word or GamValueKind.Enumeration:
                return IsCode
                    ? $"'{Encoding.Latin1.GetString(Raw)}'"
                    : (Word ?? 0).ToString(CultureInfo.InvariantCulture);
            default:
                return "0x" + Convert.ToHexString(Raw);
        }
    }

    private static bool IsFourCharacterCode(byte[] raw)
    {
        return raw.Length == 4 && Array.TrueForAll(raw, b => b is >= 0x20 and < 0x7F);
    }
}