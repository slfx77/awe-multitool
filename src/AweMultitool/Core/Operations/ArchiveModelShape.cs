// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Operations;

/// <summary>Describes one original shape occurrence without substituting display fallbacks for source identity.</summary>
/// <param name="Ordinal">The original all-entry directory position, including intervening nonshape records.</param>
/// <param name="Name">The exact authored name; it may be empty or duplicated.</param>
/// <param name="Id">The original signed chunk identifier; it need not be unique.</param>
internal sealed record ArchiveModelShape(int Ordinal, string Name, int Id);
