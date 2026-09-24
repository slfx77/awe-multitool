// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Ase;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>The current best donor and its ranking keys; other candidates retain only occurrence identities.</summary>
internal sealed record AseDonorCandidate(AssetReference Reference, AseScene Scene, SceneSourceProvenance Provenance,
    bool MatchesClass, int SharedPrefixLength);
