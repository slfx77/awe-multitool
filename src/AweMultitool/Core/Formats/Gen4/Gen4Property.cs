namespace AweMultitool.Core.Formats.Gen4;

/// <summary>One <c>key=value</c> pair, the unit both a level object and a <c>.def</c> are made of.</summary>
public sealed record Gen4Property(string Key, string Value);