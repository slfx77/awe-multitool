// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>Identifies qualified SDK conversion behavior independently of the stored root-motion fields.</summary>
internal enum Gr2RootMotionConversion
{
    /// <summary>No conversion result has been established for the source schema.</summary>
    Unknown = 0,

    /// <summary>Granny 2.4.0.10 initializes the missing pointer to null for the observed 124-byte legacy schema.</summary>
    Granny24010Legacy124Null
}
