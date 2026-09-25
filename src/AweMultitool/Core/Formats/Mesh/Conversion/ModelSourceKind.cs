namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>The explicit producer of a normalized document; names and extensions are not routing evidence.</summary>
public enum ModelSourceKind
{
    /// <summary>A prepared document without a declared reader family; export admission does not imply native source support.</summary>
    Generic,

    /// <summary>An ASE scene already processed by the native coordinate, surface and morph builder.</summary>
    Ase,

    /// <summary>A Granny 1 document built through its explicit skeleton, mesh and binding reader.</summary>
    Granny1,

    /// <summary>A Granny 2 document built through its reflected model and animation reader.</summary>
    Granny2,

    /// <summary>OMT shapes converted with their container material, texture and collision policy.</summary>
    Omt
}
