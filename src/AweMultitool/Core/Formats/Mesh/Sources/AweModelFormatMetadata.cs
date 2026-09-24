// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Catalog;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Describes the exact registered AWE model paths independently of broader legacy format readers.</summary>
internal static class AweModelFormatMetadata
{
    private const string UnitPolicy = "Physical source units are unresolved. Inspection and validation retain Unknown units. Conversion and resolved fidelity require source-meters-per-unit; the supplied value is recorded as Assumed, not verified game scale.";

    /// <summary>ASE admission from the registered revision-200 original-source adapter.</summary>
    internal static ModelSourceFormatMetadata Ase { get; } = new("3ds Max ASCII scene",
        ["ASE revision 200, ASCII or valid UTF-8"], SceneUnits.Unknown, UnitPolicy,
    [
        new("recognition", "An ASE signature and complete revision token", "Content recognition supports revision 200 only; file extensions do not select a reader."),
        new("geometry", "Supported original ASE mesh records", "Retains source geometry, placements, faces, attributes and a separate syntax coverage census. Corrupt references or unsupported structural content remain explicit."),
        new("images", "Encoded texture companions within the retained source", "Inspection preserves original encoded data without decoding pixels. Missing or unsupported material interpretation is reported rather than replaced by a guessed successful material."),
        new("selection", "A single ASE source", "OMT shape and Granny animation selectors are rejected for this reader.")
    ]);

    /// <summary>OMT admission from the strict container and original shape reader.</summary>
    internal static ModelSourceFormatMetadata Omt { get; } = new("OMT model container",
        ["0MF2 container; selected OmShape revision 2"], SceneUnits.Unknown, UnitPolicy,
    [
        new("recognition", "OMT formatted-stream signatures", "The registered path supports a complete 0MF2 header; recognized 0MFS and 0MF3 variants are unsupported."),
        new("selection", "A container with more than one shape", "Requires omt-shape-ordinal for an exact original directory occurrence. A sole shape is selected automatically."),
        new("geometry", "An admitted original OmShape", "Preserves original geometry and in-container source identities with a complete directory census; unsupported revisions or extents fail explicitly."),
        new("materials", "Referenced materials and canvases", "Resolves them within the retained container. Inspection preserves encoded constituents; conversion preparation remains subject to actual decoder and material support.")
    ]);

    /// <summary>Granny 1 admission without inventing a numeric source revision.</summary>
    internal static ModelSourceFormatMetadata Grn { get; } = new("Granny 1 model",
        ["Original Granny 1 signature at offset 0x40; numeric revision is not identified"], SceneUnits.Unknown, UnitPolicy,
    [
        new("recognition", "The registered Granny 1 content signature", "Requires the original header and bounded source structure. Signature recognition does not imply every tag or source feature is supported."),
        new("geometry", "Supported original model and skeleton records", "Reads original geometry and bindings into shared source state, retaining independent source coverage and explicit unsupported content."),
        new("animation", "Own or explicitly selected external animation", "Uses the captured Granny animation options and retained companion occurrence. Skeleton mismatches and ambiguous or unsupported choices are not silently rebound."),
        new("materials", "Inspection of source material and texture records", "Retains encoded constituents, companion identities and unfinished preparation requirements. Pixel-free inspection does not establish conversion or rendered material parity.")
    ]);

    /// <summary>Granny 2 admission from the current little-endian revision-six adapter.</summary>
    internal static ModelSourceFormatMetadata Gr2 { get; } = new("Granny 2 model",
        ["Little-endian header format 0, revision 6"], SceneUnits.Unknown, UnitPolicy,
    [
        new("recognition", "A Granny 2 signature and supported header", "The registered adapter admits little-endian format 0 revision 6; other recognized header variants remain unsupported."),
        new("geometry", "Supported original models, placements and rigs", "Preserves source geometry and binding identities with an independent coverage census; malformed references and unsupported interpretations remain explicit."),
        new("animation", "Own or explicitly selected external animation", "Retains exact source selection and validates skeleton correspondence. Matrix/basis animation retained by the reader may exceed a selected writer or renderer's support."),
        new("materials", "Inspection of source materials and embedded images", "Retains original encoded constituents and preparation requirements under aggregate bounds. Art-tool metadata is not treated as verified physical game units.")
    ]);
}
