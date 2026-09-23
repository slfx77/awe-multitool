namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>One triangle: corner vertex indices and the sub-material it uses.</summary>
public readonly record struct AseFace(int A, int B, int C, int MaterialId);