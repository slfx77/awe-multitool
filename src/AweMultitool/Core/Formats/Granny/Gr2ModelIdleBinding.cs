using System.Security.Cryptography;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Resolves a measured LCP NPC's default idle through its exact installation and engine revision.</summary>
/// <remarks>This profile supplies a repeatable initial idle representative. Scene override lists,
/// gameplay conditions and later randomized idle transitions are not simulated. Numbered bones and
/// filenames outside this measured profile never establish an idle role.</remarks>
internal static class Gr2ModelIdleBinding
{
    internal const string Profile = "lcp-winthorp-default-idle1-v1";
    internal const string ExecutableRevision = "c2c0d2c87ac55971c60a2741f83cabd7336c3737b512f651377d2a9aaa4d6742";
    internal const int ExecutableLength = 860_160;
    internal const int MaximumSceneBytes = 512 * 1024;
    private static readonly Gr2NpcIdleProfile[] Profiles =
    [
        new(Profile, "Models/biologist/biologist_model.GR2",
            "scenes/L3D_jellyfields/JF_prof.sb5", "biologist_idle1.GR2"),
        new("lcp-newsreporter-default-idle1-v1", "Models/NewsReporter/reporter_model.GR2",
            "scenes/L3C_jellyCon/JC_report.sb5", "reporter_idle1.GR2")
    ];

    /// <summary>Reads bounded local revision evidence before admitting the measured engine-default clip.</summary>
    /// <param name="modelPath">The selected original model occurrence within its installation.</param>
    /// <param name="content">Optional same-read transcript used by persistent artwork identity.</param>
    /// <param name="cancellationToken">Cancels evidence admission, reading and hashing.</param>
    /// <returns>The local default idle, or null for another model, revision, missing executable or unreadable evidence.</returns>
    internal static ModelIdleBinding? Find(string modelPath, SourceReadFingerprint? content = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        cancellationToken.ThrowIfCancellationRequested();
        var executable = ExecutableForModel(modelPath, out var profile);
        if (executable is null) return null;
        try
        {
            var bytes = SourceFileRead.ReadAllBytes(executable, ExecutableLength, content, cancellationToken);
            if (bytes.Length != ExecutableLength) return null;
            var digest = SHA256.HashData(bytes);
            cancellationToken.ThrowIfCancellationRequested();
            if (!HasVerifiedRevision(digest)) return null;
            var scenePath = Path.Combine(Path.GetDirectoryName(executable)!, profile.ScenePath.Replace('/', Path.DirectorySeparatorChar));
            var evidence = SourceFileRead.ReadAllBytes(scenePath, MaximumSceneBytes, content, cancellationToken);
            using var scene = SceneFile.Parse(evidence, scenePath, cancellationToken);
            return Match(modelPath, digest, scene, cancellationToken);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Matches the measured source, local NPC scene declaration and exact engine revision without filesystem access.</summary>
    /// <param name="modelPath">The selected path, whose directory identity must match the measured installation profile.</param>
    /// <param name="executableSha256">The full digest of that installation's executable.</param>
    /// <param name="scene">The parsed installation-local evidence, retained only for this admission.</param>
    /// <param name="cancellationToken">Cancels record admission before a binding is published.</param>
    /// <returns>The deterministic engine-default idle and its provenance, or null when either identity differs.</returns>
    internal static ModelIdleBinding? Match(string modelPath, ReadOnlySpan<byte> executableSha256,
        SceneDocument scene, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        if (ExecutableForModel(modelPath, out var profile) is null || !HasVerifiedRevision(executableSha256) ||
            !HasDefaultNpcRole(scene, profile, cancellationToken))
            return null;
        var animation = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modelPath))!, profile.AnimationFile);
        return CreateBinding(animation, profile);
    }

    /// <summary>Locates measured evidence inside the selected model's own source-relative installation prefix.</summary>
    /// <param name="relativeModelPath">The canonical retained source path.</param>
    /// <param name="executablePath">The source-local executable path on success, or empty on failure.</param>
    /// <param name="scenePath">The source-local authored NPC evidence path on success, or empty on failure.</param>
    /// <returns>Whether the exact measured source suffix is present without unsafe path aliases.</returns>
    internal static bool TryGetSourceEvidence(string relativeModelPath, out string executablePath, out string scenePath)
    {
        executablePath = string.Empty;
        scenePath = string.Empty;
        if (!SourceRelativeFilePath.TryNormalize(relativeModelPath, out var path) ||
            !TrySelectProfile(path, out var profile, out var prefix)) return false;
        executablePath = prefix + "sb_lcp.exe";
        scenePath = prefix + profile.ScenePath;
        return true;
    }

    /// <summary>Matches a source-relative actor using the same executable revision and complete NPC declaration as physical browsing.</summary>
    /// <param name="relativeModelPath">The original catalog path inside its installation prefix.</param>
    /// <param name="executableSha256">Digest of the exact source-local executable occurrence.</param>
    /// <param name="scene">The parsed source-local scene evidence, including its authored installation-relative self path.</param>
    /// <param name="cancellationToken">Cancels admission before any result is returned.</param>
    /// <returns>The verified source-relative idle and its provenance, or null for unsupported identity or evidence.</returns>
    internal static ModelIdleBinding? MatchSource(string relativeModelPath, ReadOnlySpan<byte> executableSha256,
        SceneDocument scene, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SourceRelativeFilePath.TryNormalize(relativeModelPath, out var path) ||
            !TrySelectProfile(path, out var profile, out _) || !HasVerifiedRevision(executableSha256) ||
            !HasDefaultNpcRole(scene, profile, cancellationToken)) return null;
        return CreateBinding(path[..(path.LastIndexOf('/') + 1)] + profile.AnimationFile, profile);
    }

    /// <summary>Retains the same measured role and display evidence for either path representation.</summary>
    /// <param name="animation">The caller's exact physical or source-relative sibling animation.</param>
    /// <param name="profile">The measured actor identity and engine-selected clip name.</param>
    /// <returns>The deterministic idle and original engine provenance.</returns>
    private static ModelIdleBinding CreateBinding(string animation, Gr2NpcIdleProfile profile)
    {
        return new ModelIdleBinding(animation, profile.Identity, ExecutableRevision,
            DocumentText.Resource("Models.Thumbnail.EngineDefaultIdle", "idle1", profile.AnimationFile, ExecutableRevision));
    }

    /// <summary>Checks the complete observed digest without treating a prefix or filename as revision evidence.</summary>
    /// <param name="digest">SHA-256 of the bounded executable read.</param>
    /// <returns>Whether the measured activation and companion-resolution instructions apply.</returns>
    private static bool HasVerifiedRevision(ReadOnlySpan<byte> digest) => digest.Length == 32 &&
        string.Equals(Convert.ToHexString(digest), ExecutableRevision, StringComparison.OrdinalIgnoreCase);

    /// <summary>Requires one complete NPC declaration with the measured inheritance chain and no animation override tuples.</summary>
    /// <param name="scene">The exact parsed bytes recorded in the artwork fingerprint.</param>
    /// <param name="profile">The measured source and local scene whose declaration is required.</param>
    /// <param name="cancellationToken">Cancels the bounded record walk.</param>
    /// <returns>Whether this source has one unambiguous default NPC idle role in the measured scene.</returns>
    private static bool HasDefaultNpcRole(SceneDocument scene, Gr2NpcIdleProfile profile, CancellationToken cancellationToken)
    {
        if (!scene.IsComplete || scene.Generation != SceneGeneration.Generation3 ||
            !string.Equals(scene.SelfPath.Replace('\\', '/'), profile.ScenePath, StringComparison.OrdinalIgnoreCase)) return false;
        var found = false;
        for (var index = 0; index < scene.Records.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var record = scene.Records[index];
            if (!string.Equals(record.Name.Replace('\\', '/'), profile.ModelPath, StringComparison.OrdinalIgnoreCase)) continue;
            if (found || record.Code != "NPCX" || record.Version != 43 || index + 4 >= scene.Records.Count) return false;
            var animation = scene.Records[index + 2];
            if (scene.Records[index + 1].Code != "MODL" || animation.Code != "ANIM" ||
                animation.Version != 8 || animation.Length != 32 ||
                scene.Records[index + 3].Code != "WALK" || scene.Records[index + 4].Code != "IDLE") return false;
            found = true;
        }
        return found;
    }

    /// <summary>Locates revision evidence only for the exact measured NPC source inside its own Models directory.</summary>
    /// <param name="modelPath">The original selected source path.</param>
    /// <param name="profile">The measured profile on success; unspecified for an unsupported path.</param>
    /// <returns>The installation-local executable path, or null for unsupported source occurrences.</returns>
    private static string? ExecutableForModel(string modelPath, out Gr2NpcIdleProfile profile)
    {
        var path = Path.GetFullPath(modelPath).Replace('\\', '/');
        return TrySelectProfile(path, out profile, out var prefix)
            ? Path.GetFullPath(Path.Combine(prefix, "sb_lcp.exe")) : null;
    }

    /// <summary>Matches a complete measured path suffix while preserving the caller's installation boundary.</summary>
    /// <param name="path">A normalized physical or source-relative path using forward slashes.</param>
    /// <param name="profile">The exact measured actor profile on success; unspecified otherwise.</param>
    /// <param name="prefix">The original installation prefix, including its trailing slash when present.</param>
    /// <returns>Whether a complete model suffix follows a path boundary, without matching partial directory names.</returns>
    private static bool TrySelectProfile(string path, out Gr2NpcIdleProfile profile, out string prefix)
    {
        foreach (var candidate in Profiles)
        {
            if (!path.EndsWith(candidate.ModelPath, StringComparison.OrdinalIgnoreCase)) continue;
            var prefixLength = path.Length - candidate.ModelPath.Length;
            if (prefixLength > 0 && path[prefixLength - 1] != '/') continue;
            profile = candidate;
            prefix = path[..prefixLength];
            return true;
        }
        profile = null!;
        prefix = string.Empty;
        return false;
    }
}
