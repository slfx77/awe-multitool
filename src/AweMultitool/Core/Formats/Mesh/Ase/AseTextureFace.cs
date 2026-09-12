namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>Texture-coordinate indices for one triangle's corners.</summary>
public readonly record struct AseTextureFace(int A, int B, int C);