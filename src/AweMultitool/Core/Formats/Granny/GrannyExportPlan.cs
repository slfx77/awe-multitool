namespace AweMultitool.Core.Formats.Granny;

/// <summary>One source file and the collision-safe relative identity shared by all of its exports.</summary>
public sealed record GrannyExportPlan(string SourcePath, string RelativeSourcePath);