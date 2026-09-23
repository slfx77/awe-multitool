using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one exact cabinet record and destination without acquiring or replacing a source owner.</summary>
/// <param name="Source">The already opened cabinet snapshot; the caller retains its lease or direct owner through batch completion.</param>
/// <param name="Reference">The original catalog identity whose relative output path is already planned by this source.</param>
/// <param name="OutputRoot">The captured destination; existing files remain protected by the original export operation.</param>
/// <remarks>The batch job token is independent of source replacement and preview cancellation. References and source contents are borrowed, not deep-copied.</remarks>
internal sealed record CabinetExportItemRequest(InstallShieldAssetSource Source, AssetReference Reference, string OutputRoot);
