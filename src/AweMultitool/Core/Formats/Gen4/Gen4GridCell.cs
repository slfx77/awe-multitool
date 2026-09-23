namespace AweMultitool.Core.Formats.Gen4;

/// <summary>One integer cell addressed by the engine, in stored column/row order.</summary>
public readonly record struct Gen4GridCell(int Column, int Row);