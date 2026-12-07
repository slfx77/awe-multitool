using System.Security.Cryptography;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Resolves measured actors' initial idles through their exact installation and engine revision.</summary>
/// <remarks>This profile supplies a repeatable initial idle representative. Scene override lists,
/// gameplay conditions and later randomized idle transitions are not simulated. Numbered bones and
/// filenames outside this measured profile never establish an idle role.</remarks>
internal static class Gr2ModelIdleBinding
{
    internal const string Profile = "lcp-winthorp-default-idle1-v1";
    internal const string ExecutableRevision = "c2c0d2c87ac55971c60a2741f83cabd7336c3737b512f651377d2a9aaa4d6742";
    internal const int ExecutableLength = 860_160;
    internal const int MaximumSceneBytes = 512 * 1024;
    internal const string BfbbProfile = "bfbb-bbpl-sb-initial-idle1-v1";
    internal const string BfbbExecutableRevision = "78090f8c9a5408e40a12c5d9256c12688e2c6fd25b42bf4cc9e1e5d116628a07";
    internal const int BfbbExecutableLength = 659_456;
    internal const string BfbbModelRevision = "27fccfd74e8c26097cf6c3b9a87bc06108760a1de6f9c3ddfe47823b99b3bf65";
    internal const string MovieSpongeBobProfile = "movie-sb-initial-idle1-clothes-v1";
    internal const string MoviePatrickProfile = "movie-patrick-initial-idle1-patpants-v1";
    internal const string MovieExecutableRevision = "06f87c472db173f988f634958db053f5651b8e0b79c6380810f21dd5c13faf3c";
    internal const int MovieExecutableLength = 520_192;
    internal const string MovieSpongeBobModelRevision = "df7790c722a5564094f6f227b92deb9efc77eed729ee46b8c5ed0ae71d032d07";
    internal const string MoviePatrickModelRevision = "823dcd40c36b1eddabc366e21b4a5a25c3a3376f46705c4891b0455a73320c58";
    private static readonly Gr2NpcIdleProfile[] Profiles =
    [
        new(Profile, "Models/biologist/biologist_model.GR2",
            "scenes/L3D_jellyfields/JF_prof.sb5", "biologist_idle1.GR2",
            "sb_lcp.exe", ExecutableLength, ExecutableRevision, SceneGeneration.Generation3,
            "NPCX", 43, "Models/biologist/biologist_model.GR2"),
        new("lcp-newsreporter-default-idle1-v1", "Models/NewsReporter/reporter_model.GR2",
            "scenes/L3C_jellyCon/JC_report.sb5", "reporter_idle1.GR2",
            "sb_lcp.exe", ExecutableLength, ExecutableRevision, SceneGeneration.Generation3,
            "NPCX", 43, "Models/NewsReporter/reporter_model.GR2"),
        new(BfbbProfile, "Models/People/sb/SB_Model.GR2", "Scenes/bbmga01.scn3", "SB_Idle1.GR2",
            "sb3.exe", BfbbExecutableLength, BfbbExecutableRevision, SceneGeneration.Generation2,
            "BBPL", 18, "sb", 114, BfbbModelRevision, "outfit1_Model.GR2"),
        // The SpongeBob SquarePants Movie, sb4.exe: character set-up at 0x42AFB0 reads the saved "wearing <name>"
        // value. With none, a name containing "patrick" receives patpants, a name containing "sb" receives clothes
        // from chapter 2 on, and idle1 starts. The item loader at 0x414C00 composes items\Chapter%d\%sb_model.gr2
        // and creates every model of that file against the actor. Chapter 3 is the first chapter from 2 on that
        // ships the clothes file (its bytes equal every other chapter's); chapter 1 ships Patrick's.
        new(MovieSpongeBobProfile, "Models/sb/sb_model.GR2", null, "sb_idle1.GR2",
            "sb4.exe", MovieExecutableLength, MovieExecutableRevision, SceneGeneration.Generation3,
            string.Empty, 0, "sb", ModelSha256: MovieSpongeBobModelRevision,
            InitialItemPath: "Items/Chapter3/clothesb_model.GR2"),
        new(MoviePatrickProfile, "Models/patrick/patrick_model.gr2", null, "patrick_idle1.GR2",
            "sb4.exe", MovieExecutableLength, MovieExecutableRevision, SceneGeneration.Generation3,
            string.Empty, 0, "patrick", ModelSha256: MoviePatrickModelRevision,
            InitialItemPath: "Items/Chapter1/patpantsb_model.gr2")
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
            var bytes = SourceFileRead.ReadAllBytes(executable, profile.ExecutableLength, content, cancellationToken);
            if (bytes.Length != profile.ExecutableLength) return null;
            var digest = SHA256.HashData(bytes);
            cancellationToken.ThrowIfCancellationRequested();
            if (!HasVerifiedRevision(digest, profile)) return null;
            if (profile.ScenePath is null) return Match(modelPath, digest, null, cancellationToken);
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
    /// <param name="scene">The parsed installation-local evidence, retained only for this admission; null for a
    /// profile whose verified executable alone establishes the role.</param>
    /// <param name="cancellationToken">Cancels record admission before a binding is published.</param>
    /// <returns>The deterministic engine-default idle and its provenance, or null when either identity differs.</returns>
    internal static ModelIdleBinding? Match(string modelPath, ReadOnlySpan<byte> executableSha256,
        SceneDocument? scene, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        cancellationToken.ThrowIfCancellationRequested();
        if (ExecutableForModel(modelPath, out var profile) is not { } executable ||
            !HasVerifiedRevision(executableSha256, profile) ||
            !HasRoleEvidence(scene, profile, cancellationToken, out var initialOutfit))
            return null;
        var modelDirectory = Path.GetDirectoryName(Path.GetFullPath(modelPath))!;
        string? outfit = null;
        if (initialOutfit)
        {
            outfit = profile.InitialItemPath is { } item
                ? Path.Combine(Path.GetDirectoryName(executable)!, item.Replace('/', Path.DirectorySeparatorChar))
                : Path.Combine(modelDirectory, profile.InitialOutfitFile!);
        }
        return CreateBinding(Path.Combine(modelDirectory, profile.AnimationFile), profile, outfit);
    }

    /// <summary>Locates measured evidence inside the selected model's own source-relative installation prefix.</summary>
    /// <param name="relativeModelPath">The canonical retained source path.</param>
    /// <param name="executablePath">The source-local executable path on success, or empty on failure.</param>
    /// <param name="scenePath">The source-local authored NPC evidence path on success, or empty on failure.</param>
    /// <returns>Whether the exact measured source suffix is present without unsafe path aliases.</returns>
    internal static bool TryGetSourceEvidence(string relativeModelPath, out string executablePath, out string scenePath)
        => TryGetSourceEvidence(relativeModelPath, out executablePath, out scenePath, out _);

    /// <summary>Returns the selected profile's engine bounds alongside its same-installation evidence paths.</summary>
    /// <param name="relativeModelPath">The canonical retained source path.</param>
    /// <param name="executablePath">The source-local executable path on success.</param>
    /// <param name="scenePath">The source-local declaration path on success; empty when the profile's verified
    /// executable alone establishes the role.</param>
    /// <param name="profile">The measured profile on success; unspecified otherwise.</param>
    /// <returns>Whether the complete source suffix identifies one measured actor.</returns>
    internal static bool TryGetSourceEvidence(string relativeModelPath, out string executablePath, out string scenePath,
        out Gr2NpcIdleProfile profile)
    {
        executablePath = string.Empty;
        scenePath = string.Empty;
        profile = null!;
        if (!SourceRelativeFilePath.TryNormalize(relativeModelPath, out var path) ||
            !TrySelectProfile(path, out profile, out var prefix)) return false;
        executablePath = prefix + profile.ExecutableFile;
        scenePath = profile.ScenePath is null ? string.Empty : prefix + profile.ScenePath;
        return true;
    }

    /// <summary>Matches a source-relative actor using the same executable revision and complete NPC declaration as physical browsing.</summary>
    /// <param name="relativeModelPath">The original catalog path inside its installation prefix.</param>
    /// <param name="executableSha256">Digest of the exact source-local executable occurrence.</param>
    /// <param name="scene">The parsed source-local scene evidence, including its authored installation-relative self
    /// path; null for a profile whose verified executable alone establishes the role.</param>
    /// <param name="cancellationToken">Cancels admission before any result is returned.</param>
    /// <returns>The verified source-relative idle and its provenance, or null for unsupported identity or evidence.</returns>
    internal static ModelIdleBinding? MatchSource(string relativeModelPath, ReadOnlySpan<byte> executableSha256,
        SceneDocument? scene, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!SourceRelativeFilePath.TryNormalize(relativeModelPath, out var path) ||
            !TrySelectProfile(path, out var profile, out var prefix) || !HasVerifiedRevision(executableSha256, profile) ||
            !HasRoleEvidence(scene, profile, cancellationToken, out var initialOutfit)) return null;
        var modelDirectory = path[..(path.LastIndexOf('/') + 1)];
        string? outfit = null;
        if (initialOutfit)
        {
            outfit = profile.InitialItemPath is { } item ? prefix + item : modelDirectory + profile.InitialOutfitFile;
        }
        return CreateBinding(modelDirectory + profile.AnimationFile, profile, outfit);
    }

    /// <summary>Recognizes a path whose profile can supply an initial outfit or worn item, before any evidence is read.</summary>
    /// <param name="relativeModelPath">The canonical retained source path of the selected model.</param>
    /// <returns>Whether the qualified initial-appearance preparation applies to this candidate.</returns>
    internal static bool IsInitialAppearanceCandidate(string relativeModelPath) =>
        TryGetSourceEvidence(relativeModelPath, out _, out _, out var profile) && profile.HasInitialAppearance;

    /// <summary>Tells whether a verified binding came from a profile that also qualifies an initial outfit or worn item.</summary>
    /// <param name="binding">A binding returned by this class or another verified registration.</param>
    /// <returns>Whether the binding's profile owns an initial appearance; false for every other owner.</returns>
    internal static bool OwnsInitialAppearance(ModelIdleBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        return Array.Find(Profiles, candidate => candidate.Identity == binding.OwnerIdentity) is { HasInitialAppearance: true };
    }

    /// <summary>Retains the same measured role and display evidence for either path representation.</summary>
    /// <param name="animation">The caller's exact physical or source-relative sibling animation.</param>
    /// <param name="profile">The measured actor identity and engine-selected clip name.</param>
    /// <param name="initialOutfit">The qualified initial outfit or worn item in the caller's path form, or null.</param>
    /// <returns>The deterministic idle and original engine provenance.</returns>
    private static ModelIdleBinding CreateBinding(string animation, Gr2NpcIdleProfile profile, string? initialOutfit)
    {
        return new ModelIdleBinding(animation, profile.Identity, profile.ExecutableSha256,
            DocumentText.Resource("Models.Thumbnail.EngineDefaultIdle", "idle1", profile.AnimationFile, profile.ExecutableSha256))
        {
            InitialOutfitPath = initialOutfit
        };
    }

    /// <summary>Applies the profile's own kind of evidence: a scene declaration, or the verified executable alone.</summary>
    /// <param name="scene">The parsed declaration, or null when the caller read none.</param>
    /// <param name="profile">The measured profile already matched by path and executable revision.</param>
    /// <param name="cancellationToken">Cancels the bounded record walk.</param>
    /// <param name="initialOutfit">Whether the same evidence qualifies the initial outfit or worn item.</param>
    /// <returns>Whether the evidence the profile requires is present and no other kind was substituted.</returns>
    private static bool HasRoleEvidence(SceneDocument? scene, Gr2NpcIdleProfile profile,
        CancellationToken cancellationToken, out bool initialOutfit)
    {
        initialOutfit = false;
        if (profile.ScenePath is null)
        {
            // The executable's set-up code selects idle and item by character name; a scene would be another profile's.
            initialOutfit = scene is null && profile.InitialItemPath is not null;
            return scene is null;
        }
        return scene is not null && HasDefaultNpcRole(scene, profile, cancellationToken, out initialOutfit);
    }

    /// <summary>Checks the complete observed digest without treating a prefix or filename as revision evidence.</summary>
    /// <param name="digest">SHA-256 of the bounded executable read.</param>
    /// <param name="profile">The measured engine whose instructions establish this actor's initial idle.</param>
    /// <returns>Whether the measured activation and companion-resolution instructions apply.</returns>
    private static bool HasVerifiedRevision(ReadOnlySpan<byte> digest, Gr2NpcIdleProfile profile) => digest.Length == 32 &&
        string.Equals(Convert.ToHexString(digest), profile.ExecutableSha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>Qualifies a prepared initial pose independently of whether a measured portrait crop exists.</summary>
    /// <param name="binding">The verified same-installation idle role.</param>
    /// <param name="scene">The complete native model with already-read source provenance and selected clip.</param>
    /// <param name="cancellationToken">Cancellation before source and anatomy admission.</param>
    /// <returns>Whether this exact profile permits the prepared actor; LCP retains its anatomy requirement.</returns>
    internal static bool AdmitsPreparedModel(ModelIdleBinding binding, ModelDocument scene,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        return scene.Animations.Count == 1 && AdmitsSourceModel(binding, scene, cancellationToken);
    }

    /// <summary>Qualifies the already-read standalone actor before an independently selected outfit changes its source scope.</summary>
    internal static bool AdmitsSourceModel(ModelIdleBinding binding, ModelDocument scene,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        var profile = Array.Find(Profiles, candidate => candidate.Identity == binding.OwnerIdentity);
        if (profile is null || binding.ExecutableSha256 != profile.ExecutableSha256 ||
            scene.SourceFormat is not ("Granny2" or "awt.gr2")) return false;
        return profile.ModelSha256 is { } digest
            ? string.Equals(scene.SourceProvenance?.Sha256, digest, StringComparison.OrdinalIgnoreCase)
            : Gr2PortraitBinding.TryCreate(scene, cancellationToken) is not null;
    }

    /// <summary>Requires one complete NPC declaration with the measured inheritance chain and no animation override tuples.</summary>
    /// <param name="scene">The exact parsed bytes recorded in the artwork fingerprint.</param>
    /// <param name="profile">The measured source and local scene whose declaration is required.</param>
    /// <param name="cancellationToken">Cancels the bounded record walk.</param>
    /// <param name="initialOutfit">Whether the matching record contains the independently measured initial outfit field.</param>
    /// <returns>Whether this source has one unambiguous default NPC idle role in the measured scene.</returns>
    private static bool HasDefaultNpcRole(SceneDocument scene, Gr2NpcIdleProfile profile, CancellationToken cancellationToken,
        out bool initialOutfit)
    {
        initialOutfit = false;
        if (!scene.IsComplete || scene.Generation != profile.SceneGeneration ||
            scene.Generation == SceneGeneration.Generation3 &&
            !string.Equals(scene.SelfPath.Replace('\\', '/'), profile.ScenePath, StringComparison.OrdinalIgnoreCase)) return false;
        var found = false;
        for (var index = 0; index < scene.Records.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var record = scene.Records[index];
            if (!string.Equals(record.Name.Replace('\\', '/'), profile.RecordName, StringComparison.OrdinalIgnoreCase)) continue;
            if (found || record.Code != profile.RecordCode || record.Version != profile.RecordVersion) return false;
            if (profile.RecordLength is { } length)
            {
                if (record.Length != length || record.ExtraBlocks != 0) return false;
                if (profile.Identity == BfbbProfile && profile.InitialOutfitFile is not null)
                {
                    // BBPL18's measured field is a bounded C string; padding after its NUL is not zero-filled.
                    // See docs/granny2-idle-evidence.md. Other names do not establish a different outfit profile.
                    var data = record.Data;
                    if (data.Length >= 104)
                    {
                        var field = data.Span.Slice(72, 32);
                        initialOutfit = field.IndexOf((byte)0) == 7 && field[..7].SequenceEqual("outfit1"u8);
                    }
                }
                found = true;
                continue;
            }
            if (index + 4 >= scene.Records.Count) return false;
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
            ? Path.GetFullPath(Path.Combine(prefix, profile.ExecutableFile)) : null;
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
