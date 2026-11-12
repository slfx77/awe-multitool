// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Resolves supported source anatomy for the shared portrait measurement and framing pipeline.</summary>
internal static class ModelPortraitBinding
{
    /// <summary>Invalidates registered-reader artwork whose source identity previously bypassed anatomy dispatch.</summary>
    internal const string RegisteredProfile = "awt-registered-granny-portrait-v1";

    /// <summary>Resolves a source-specific head, face and shoulder region without changing the selected pose.</summary>
    /// <param name="scene">The exact retained normalized document used by the preview or capture.</param>
    /// <param name="cancellationToken">Cancellation while admitting source anatomy and indexed influences.</param>
    /// <returns>A binding for verified anatomy, or null for unsupported or ambiguous source profiles.</returns>
    /// <exception cref="InvalidDataException">Present authored anatomy contradicts its normalized hierarchy.</exception>
    internal static PortraitAnatomyBinding? TryCreate(ModelDocument scene, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        return GetSourceKind(scene) switch
        {
            ModelSourceKind.Granny1 => GrnPortraitBinding.TryCreate(scene)?.Anatomy,
            ModelSourceKind.Granny2 => Gr2PortraitBinding.TryCreate(scene, cancellationToken),
            _ => null
        };
    }

    /// <summary>Requires supported authored anatomy before the native portrait capture creates its framing request.</summary>
    /// <param name="scene">The exact retained scene used by capture, including any qualified outfit composition.</param>
    /// <param name="cancellationToken">Cancellation while validating the source's authored portrait region.</param>
    /// <returns>The ordinary facial binding, or null when an admitted BFBB or EOM region supplies the crop.</returns>
    /// <exception cref="ArgumentNullException">The scene is null.</exception>
    /// <exception cref="NotSupportedException">The source has no supported authored portrait anatomy.</exception>
    /// <exception cref="InvalidDataException">Present authored anatomy is malformed.</exception>
    /// <exception cref="OperationCanceledException">Portrait admission is canceled.</exception>
    internal static PortraitAnatomyBinding? RequireCaptureBinding(ModelDocument scene, CancellationToken cancellationToken = default)
    {
        var portrait = TryCreate(scene, cancellationToken);
        if (portrait is null && BfbbPortraitBinding.ResolveNodes(scene, cancellationToken) is null &&
            GrnEomPortraitBinding.ResolveNodes(scene, cancellationToken) is null)
            throw new NotSupportedException("--portrait requires supported Granny 1/2 authored face or head-region anatomy; this source has no supported binding.");
        return portrait;
    }

    /// <summary>Describes the actual supported crop without calling a head-only region a resolved facial-landmark binding.</summary>
    /// <param name="scene">The exact scene used by capture.</param>
    /// <param name="hasFaceAnatomy">Whether the caller already resolved its ordinary facial binding.</param>
    /// <param name="cancellationToken">Cancellation during EOM hierarchy admission.</param>
    /// <returns>The existing full/face caption or the application-owned head-region caption.</returns>
    internal static string FramingCaption(ModelDocument scene, bool hasFaceAnatomy, CancellationToken cancellationToken = default)
    {
        if (hasFaceAnatomy) return "Models.Thumbnail.FaceFraming";
        if (BfbbPortraitBinding.ResolveNodes(scene, cancellationToken) is not null)
            return "Models.Thumbnail.CharacterFraming";
        return GrnEomPortraitBinding.ResolveNodes(scene, cancellationToken) is not null
            ? "Models.Thumbnail.HeadFraming" : "Models.Thumbnail.FullModelFraming";
    }

    /// <summary>Recognizes only the legacy and registered reader identities supported by the existing anatomy adapters.</summary>
    /// <param name="scene">The exact document whose source identity selects an adapter, not anatomical authority.</param>
    /// <returns>The declared Granny family, or null for other and composed source formats.</returns>
    internal static ModelSourceKind? GetSourceKind(ModelDocument scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene.SourceFormat switch
        {
            "Granny1" or "awt.grn" => ModelSourceKind.Granny1,
            "Granny2" or "awt.gr2" => ModelSourceKind.Granny2,
            _ => null
        };
    }

    /// <summary>Versions only registered Granny artwork without evaluating its rig, pose or pixels.</summary>
    /// <param name="scene">The already retained scene supplying its exact reader identity.</param>
    /// <returns>The reader-specific policy field, or null to preserve other artwork identities.</returns>
    internal static string? GetRegisteredProfile(ModelDocument scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene.SourceFormat is "awt.grn" or "awt.gr2" ? RegisteredProfile + ":" + scene.SourceFormat : null;
    }
}
