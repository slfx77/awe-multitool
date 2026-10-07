// SPDX-License-Identifier: 0BSD
using System.Text.Json.Serialization;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Operations;

/// <summary>Provides the existing default JSON asset identity contract without reflection-based serialization.</summary>
/// <remarks>Default property order, escaping and the asset's null-occurrence omission remain part of the same-read
/// thumbnail fingerprint and imported model source identity for both preview and artwork preparation.</remarks>
[JsonSerializable(typeof(AssetReference))]
internal sealed partial class ArchiveModelIdentityContext : JsonSerializerContext;
