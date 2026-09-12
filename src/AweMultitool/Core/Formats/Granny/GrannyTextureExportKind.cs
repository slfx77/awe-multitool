namespace AweMultitool.Core.Formats.Granny;

/// <summary>Why one reflected Granny texture can or cannot be exported by the managed app.</summary>
public enum GrannyTextureExportKind
{
    Decoded,
    ProprietaryBink,
    Unsupported
}