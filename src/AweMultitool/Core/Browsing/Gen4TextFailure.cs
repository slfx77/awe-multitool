// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Browsing;

/// <summary>An expected discovery or read failure retained alongside successfully decoded Gen4 text occurrences.</summary>
/// <param name="Path">The original failed file path, or discovery root when enumeration itself failed.</param>
/// <param name="Message">The original failure message, without a fabricated script or definition.</param>
public sealed record Gen4TextFailure(string Path, string Message);
