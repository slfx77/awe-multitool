// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>Joined source tables in model binding order, borrowing parsed record payloads.</summary>
/// <param name="Meshes">Validated geometry bindings and their original material indices.</param>
/// <param name="Materials">Material factors and texture slot references.</param>
/// <param name="Textures">Ordered embedded texture records and optional external names.</param>
internal sealed record GrnModelSources(GrnMeshSource[] Meshes, GrnMaterialSource[] Materials, GrnTextureSource[] Textures);
