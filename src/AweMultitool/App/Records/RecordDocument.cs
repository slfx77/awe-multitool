// SPDX-License-Identifier: 0BSD

namespace AweMultitool.Records;

/// <summary>Everything <see cref="RecordView" /> draws for one record: a title, an optional caption and its sections.</summary>
/// <param name="Title">The record's title, drawn as the view's heading.</param>
/// <param name="Caption">The optional secondary line under the title.</param>
/// <param name="Sections">The sections in display order.</param>
public sealed record RecordDocument(string Title, string? Caption, IReadOnlyList<RecordSection> Sections);
