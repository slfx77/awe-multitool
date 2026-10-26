// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Resolves the original EOM character's initial idle from its authored scene prefix and verified engine.</summary>
/// <remarks>The original CHAR reader loads the prefix into actor+0x2C4, then calls slot0x118 (0x431AF0),
/// which selects idle1. Slot0xB0 (0x4041D0) resolves models/people/prefix_suffix.grn. Later scripted or
/// randomized transitions are not simulated; another model filename alone never establishes this role.</remarks>
internal static class GrnEomIdleBinding
{
    internal const string Profile = "eom-char-sb-default-idle1-v1";
    internal const string ExecutableRevision = "726d7eac5af42d47fb4737e1178264d01795f638bd20db69c772422df7c85120";
    internal const int ExecutableLength = 364_544;
    internal const int MaximumSceneBytes = 512 * 1024;
    internal const string ModelPath = "models/people/SB_Model.grn";
    internal const string ScenePath = "scenes/c1l0s1.scn";
    private const string AnimationFile = "SB_idle1.grn";

    /// <summary>Reads bounded same-installation engine and scene evidence before selecting the default clip.</summary>
    /// <param name="modelPath">The selected physical model occurrence.</param>
    /// <param name="content">Optional transcript of the exact evidence bytes consumed.</param>
    /// <param name="cancellationToken">Cancellation during bounded reads and admission.</param>
    /// <returns>The measured initial idle, or null for unsupported, missing, ambiguous or changed evidence.</returns>
    internal static ModelIdleBinding? Find(string modelPath, SourceReadFingerprint? content = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(modelPath).Replace('\\', '/');
        if (!TrySelectModel(fullPath, out var prefix)) return null;
        try
        {
            var bytes = SourceFileRead.ReadAllBytes(prefix + "sb2.exe", ExecutableLength, content, cancellationToken);
            if (bytes.Length != ExecutableLength) return null;
            var digest = SHA256.HashData(bytes);
            if (!HasVerifiedRevision(digest)) return null;
            var scenePath = prefix + ScenePath;
            var sceneBytes = SourceFileRead.ReadAllBytes(scenePath, MaximumSceneBytes, content, cancellationToken);
            using var scene = SceneFile.Parse(sceneBytes, scenePath, cancellationToken);
            return HasCharacterRole(scene, cancellationToken)
                ? CreateBinding(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modelPath))!, AnimationFile)) : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Locates the required evidence within the selected retained installation, without reading payloads.</summary>
    /// <param name="modelPath">The canonical source-relative selected model path.</param>
    /// <param name="executablePath">The source-relative executable on success.</param>
    /// <param name="scenePath">The source-relative authored character scene on success.</param>
    /// <returns>Whether the measured model has a safe complete path suffix.</returns>
    internal static bool TryGetSourceEvidence(string modelPath, out string executablePath, out string scenePath)
    {
        executablePath = string.Empty;
        scenePath = string.Empty;
        if (!SourceRelativeFilePath.TryNormalize(modelPath, out var path) || !TrySelectModel(path, out var prefix)) return false;
        executablePath = prefix + "sb2.exe";
        scenePath = prefix + ScenePath;
        return true;
    }

    /// <summary>Matches the verified engine and unique original CHAR prefix within a complete parsed scene.</summary>
    /// <param name="modelPath">The selected source-relative model occurrence.</param>
    /// <param name="executableSha256">Complete digest of that source's engine bytes.</param>
    /// <param name="scene">The source-local scene read at the path returned by <see cref="TryGetSourceEvidence"/>.</param>
    /// <param name="cancellationToken">Cancellation before and during record admission.</param>
    /// <returns>The same-source idle and provenance, or null when any required evidence differs.</returns>
    internal static ModelIdleBinding? MatchSource(string modelPath, ReadOnlySpan<byte> executableSha256,
        SceneDocument scene, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SourceRelativeFilePath.TryNormalize(modelPath, out var path) || !TrySelectModel(path, out _) ||
            !HasVerifiedRevision(executableSha256) || !HasCharacterRole(scene, cancellationToken)) return null;
        return CreateBinding(path[..(path.LastIndexOf('/') + 1)] + AnimationFile);
    }

    /// <summary>Rejects prefixes, truncated digests and unmeasured executable revisions.</summary>
    /// <param name="digest">The complete observed engine digest.</param><returns>Whether the measured instructions apply.</returns>
    internal static bool HasVerifiedRevision(ReadOnlySpan<byte> digest) => digest.Length == 32 &&
        Convert.ToHexString(digest).Equals(ExecutableRevision, StringComparison.OrdinalIgnoreCase);

    /// <summary>Requires one measured character declaration rather than deriving a role from the model's spelling.</summary>
    private static bool HasCharacterRole(SceneDocument scene, CancellationToken token)
    {
        if (!scene.IsComplete || scene.Generation != SceneGeneration.Generation2) return false;
        var found = false;
        foreach (var record in scene.Records)
        {
            token.ThrowIfCancellationRequested();
            if (!record.Name.Equals("sb", StringComparison.OrdinalIgnoreCase)) continue;
            if (found || record.Code != "CHAR" || record.Version != 32 || record.Length != 530) return false;
            found = true;
        }
        return found;
    }

    /// <summary>Matches a complete measured path suffix while retaining its installation boundary.</summary>
    private static bool TrySelectModel(string path, out string prefix)
    {
        prefix = string.Empty;
        if (!path.EndsWith(ModelPath, StringComparison.OrdinalIgnoreCase)) return false;
        var length = path.Length - ModelPath.Length;
        if (length > 0 && path[length - 1] != '/') return false;
        prefix = path[..length];
        return true;
    }

    /// <summary>Retains the existing display expression without confusing an initial idle with gameplay simulation.</summary>
    private static ModelIdleBinding CreateBinding(string animation) => new(animation, Profile, ExecutableRevision,
        DocumentText.Resource("Models.Thumbnail.EngineDefaultIdle", "idle1", AnimationFile, ExecutableRevision));
}
