namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Identifies the source reader used to prepare a model.</summary>
public enum ModelSource
{
    /// <summary>A single <c>3DSh</c> shape inside an OMT container.</summary>
    Shape,

    /// <summary>A 3ds Max ASCII export containing characters or animated props.</summary>
    Ase,

    /// <summary>An older, uncompressed Granny 1 model.</summary>
    Granny1,

    /// <summary>A reflected and Oodle-compressed Granny 2 model.</summary>
    Granny2,

    /// <summary>An existing glTF binary whose original bytes remain available for export.</summary>
    Glb
}
