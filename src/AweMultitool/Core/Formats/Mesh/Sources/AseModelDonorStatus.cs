// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Separates a suggested surface donor from absent, ambiguous or unsupported reconstruction.</summary>
public enum AseModelDonorStatus
{
    /// <summary>The original has a surface or no mesh snapshots requiring a donor.</summary>
    NotRequired,
    /// <summary>The existing ranking rules selected one exact donor occurrence.</summary>
    Resolved,
    /// <summary>No textured sibling has the existing exact ordered topology signature.</summary>
    Missing,
    /// <summary>The retained source contains names or occurrences that the game's lookup cannot distinguish.</summary>
    Ambiguous,
    /// <summary>The original has no face topology, or bounded source admission cannot support a donor search.</summary>
    Unsupported
}
