// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Ase;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Describes an optional donor suggestion while retaining the original authored scene separately.</summary>
/// <remarks>No source owner, stream or mutable cache escapes. OriginalScene remains the caller's borrowed
/// parsed snapshot; the resolver never modifies it. DonorScene is a newly parsed snapshot owned by this result.
/// This result does not replace source geometry or authorize a writer to label reconstruction exact.</remarks>
public sealed class AseModelDonorResolution
{
    /// <summary>Records source identities and snapshots the exact object map and ambiguity candidates.</summary>
    internal AseModelDonorResolution(AseModelDonorStatus status, AseScene originalScene, AssetReference originalReference,
        string reason, AseScene? donorScene = null, AssetReference? donorReference = null,
        SceneSourceProvenance? donorProvenance = null, IEnumerable<AseModelDonorObjectMapping>? objects = null,
        IEnumerable<AssetReference>? candidates = null, IEnumerable<AssetReference>? malformedPreviewDonors = null)
    {
        Status = status;
        OriginalScene = originalScene;
        OriginalReference = originalReference;
        Reason = reason;
        DonorScene = donorScene;
        DonorReference = donorReference;
        DonorProvenance = donorProvenance;
        Objects = Array.AsReadOnly((objects ?? []).ToArray());
        Candidates = Array.AsReadOnly((candidates ?? []).ToArray());
        MalformedPreviewDonors = Array.AsReadOnly((malformedPreviewDonors ?? []).ToArray());
    }

    /// <summary>The explicit search outcome, independent of the original model's validity.</summary>
    public AseModelDonorStatus Status { get; }
    /// <summary>The unchanged borrowed original scene; source semantics must continue to originate here.</summary>
    public AseScene OriginalScene { get; }
    /// <summary>The exact original occurrence, retaining archive identity rather than a basename.</summary>
    public AssetReference OriginalReference { get; }
    /// <summary>The explanation for selection, absence or ambiguity.</summary>
    public string Reason { get; }
    /// <summary>The optional strictly parsed donor, separate from the original scene and never welded.</summary>
    public AseScene? DonorScene { get; }
    /// <summary>The selected exact donor occurrence, or null when none was selected.</summary>
    public AssetReference? DonorReference { get; }
    /// <summary>The donor's original path and SHA-256, calculated before any source parsing.</summary>
    public SceneSourceProvenance? DonorProvenance { get; }
    /// <summary>Source object pairs, without collapsing equal names or deleting empty/rig objects.</summary>
    public IReadOnlyList<AseModelDonorObjectMapping> Objects { get; }
    /// <summary>Exact admitted candidate identities involved in selection or an ambiguous outcome.</summary>
    public IReadOnlyList<AssetReference> Candidates { get; }
    /// <summary>Optional surface donors skipped during preview because strict parsing failed.</summary>
    internal IReadOnlyList<AssetReference> MalformedPreviewDonors { get; }
}
