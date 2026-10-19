// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>An original texture slot whose embedded pixels take precedence over its optional external name.</summary>
/// <param name="FileName">The optional metadata filename used only when embedded pixels cannot be decoded.</param>
/// <param name="PixelRecords">Borrowed candidate pixel records in original order.</param>
internal sealed record GrnTextureSource(string? FileName, GrannyRecord[] PixelRecords)
{
    /// <summary>Gets the exact optional __ObjectName used by the engine's named material registration.</summary>
    /// <remarks>This identity is independent of FileName; absent metadata never derives a name from a path.</remarks>
    public string? RegistrationName { get; init; }
}
