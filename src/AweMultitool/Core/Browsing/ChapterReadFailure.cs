// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Browsing;

/// <summary>An expected chapter discovery or read failure retained without discarding valid scene entries.</summary>
/// <param name="Path">The failed chapter path, or source root if candidate enumeration itself failed.</param>
/// <param name="Message">The original file-system or parser message.</param>
public sealed record ChapterReadFailure(string Path, string Message);
