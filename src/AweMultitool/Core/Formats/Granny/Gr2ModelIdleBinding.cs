using System.Security.Cryptography;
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
    private const string ScenePath = "scenes/L3D_jellyfields/JF_prof.sb5";
    private const string ModelPath = "Models/biologist/biologist_model.GR2";
    private const int MaximumSceneBytes = 512 * 1024;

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
        var executable = ExecutableForModel(modelPath);
        if (executable is null) return null;
        try
        {
            var bytes = SourceFileRead.ReadAllBytes(executable, ExecutableLength, content, cancellationToken);
            if (bytes.Length != ExecutableLength) return null;
            var digest = SHA256.HashData(bytes);
            cancellationToken.ThrowIfCancellationRequested();
            if (!HasVerifiedRevision(digest)) return null;
            var scenePath = Path.Combine(Path.GetDirectoryName(executable)!, ScenePath.Replace('/', Path.DirectorySeparatorChar));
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
        if (ExecutableForModel(modelPath) is null || !HasVerifiedRevision(executableSha256) ||
            !HasDefaultNpcRole(scene, cancellationToken))
            return null;
        var animation = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modelPath))!, "biologist_idle1.GR2");
        return new ModelIdleBinding(animation, Profile, ExecutableRevision,
            DocumentText.Resource("Models.Thumbnail.EngineDefaultIdle", "idle1", "biologist_idle1.GR2", ExecutableRevision));
    }

    /// <summary>Checks the complete observed digest without treating a prefix or filename as revision evidence.</summary>
    /// <param name="digest">SHA-256 of the bounded executable read.</param>
    /// <returns>Whether the measured activation and companion-resolution instructions apply.</returns>
    private static bool HasVerifiedRevision(ReadOnlySpan<byte> digest) => digest.Length == 32 &&
        string.Equals(Convert.ToHexString(digest), ExecutableRevision, StringComparison.OrdinalIgnoreCase);

    /// <summary>Requires one complete NPC declaration with the measured inheritance chain and no animation override tuples.</summary>
    /// <param name="scene">The exact parsed bytes recorded in the artwork fingerprint.</param>
    /// <param name="cancellationToken">Cancels the bounded record walk.</param>
    /// <returns>Whether this source has one unambiguous default NPC idle role in the measured scene.</returns>
    private static bool HasDefaultNpcRole(SceneDocument scene, CancellationToken cancellationToken)
    {
        if (!scene.IsComplete || scene.Generation != SceneGeneration.Generation3 ||
            !string.Equals(scene.SelfPath.Replace('\\', '/'), ScenePath, StringComparison.OrdinalIgnoreCase)) return false;
        var found = false;
        for (var index = 0; index < scene.Records.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var record = scene.Records[index];
            if (!string.Equals(record.Name.Replace('\\', '/'), ModelPath, StringComparison.OrdinalIgnoreCase)) continue;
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
    /// <returns>The installation-local executable path, or null for unsupported source occurrences.</returns>
    private static string? ExecutableForModel(string modelPath)
    {
        var model = new FileInfo(Path.GetFullPath(modelPath));
        if (model.Directory is not { } actor || actor.Parent is not { } models || models.Parent is not { } install ||
            !string.Equals(model.Name, "biologist_model.GR2", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(actor.Name, "biologist", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(models.Name, "Models", StringComparison.OrdinalIgnoreCase)) return null;
        return Path.Combine(install.FullName, "sb_lcp.exe");
    }
}
