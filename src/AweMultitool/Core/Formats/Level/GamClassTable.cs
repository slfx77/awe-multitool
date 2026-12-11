using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Level;

/// <summary>
///     The engine's own mapping from <c>.gam</c> entity class codes to compiled-in art, recovered from
///     the game executable by the scripts under <c>tools/reverse-engineering</c>.
/// </summary>
/// <remarks>
///     <para>
///         A <c>.gam</c> object never names its mesh. Sprites resolve through <c>SpriteDatabase</c>
///         properties, but everything with a 3D body — the phone booth, rocks, trash cans, the characters —
///         gets it from its C++ class. This table carries the facts that live only in the binary: code to
///         class name, class to art, which classes are editor-only, and each level's sky container.
///     </para>
///     <para>
///         The two generation-one games share the <c>.gam</c> format and almost nothing else about it: of
///         the sequel's 87 placed classes only 53 share a code with the original, and a shared code can
///         carry different art. A table is therefore chosen per install rather than shipped as one — see
///         <see cref="ForFile" />.
///     </para>
/// </remarks>
public sealed class GamClassTable
{
    private static readonly Lazy<GamClassTable> BoyGenius =
        new(() => Load("AweMultitool.Assets.gam-classes.json", GamGame.JimmyNeutron));

    private static readonly Lazy<GamClassTable> Negatron =
        new(() => Load("AweMultitool.Assets.gam-classes-jn2.json", GamGame.JimmyNegatron));

    private static readonly ConcurrentDictionary<string, GamClassTable> ByRoot =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, GamClassEntry> _byCode;
    private readonly Dictionary<string, string> _levelContainers;
    private readonly Dictionary<string, string> _levelSkies;

    private GamClassTable(GamClassData data, GamGame game)
    {
        Game = game;
        Title = data.Title;
        Executable = data.Executable;
        ExecutableSha256 = data.ExecutableSha256;
        ExecutableLength = data.ExecutableLength;

        // A property the asset omits deserialises as null rather than as its initialiser, and only
        // the sequel's table carries levelContainers.
        _byCode = (data.Classes ?? [])
            .Where(static entry => entry.Code.Length > 0)
            .ToDictionary(static entry => entry.Code, StringComparer.Ordinal);
        _levelSkies = new Dictionary<string, string>(
            data.LevelSkies ?? [], StringComparer.OrdinalIgnoreCase);
        _levelContainers = new Dictionary<string, string>(
            data.LevelContainers ?? [], StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The first game's table. Prefer <see cref="ForFile" />, which picks per install.</summary>
    public static GamClassTable Default => BoyGenius.Value;

    internal static GamClassTable ForGame(GamGame game) =>
        game == GamGame.JimmyNegatron ? Negatron.Value : BoyGenius.Value;

    /// <summary>Which game this table describes.</summary>
    public GamGame Game { get; }

    /// <summary>The game's title, for display.</summary>
    public string Title { get; }

    /// <summary>The executable filename identifying this catalog's game.</summary>
    public string Executable { get; }

    /// <summary>The exact revision supplying verified animation evidence, or null for historical catalogs.</summary>
    public string? ExecutableSha256 { get; }

    /// <summary>The verified executable's expected byte length, or null without revision evidence.</summary>
    public long? ExecutableLength { get; }

    /// <summary>The exact executable length required by the source-relative Granny 1 idle profile.</summary>
    internal static long? SourceModelIdleExecutableLength => Negatron.Value.ExecutableLength;

    /// <summary>Finds an authored IDLE role only for the selected registered file and a byte-verified installation.</summary>
    /// <param name="modelPath">The selected source itself, directly inside the installation's grn directory.</param>
    /// <param name="content">Optional shared transcript receiving the exact executable bytes used as evidence.</param>
    /// <param name="cancellationToken">Cancellation checked around evidence lookup, reading and hashing.</param>
    /// <returns>Immutable role and revision evidence, or null for absent, unreadable, changed or unverified evidence.</returns>
    /// <exception cref="OperationCanceledException">Cancellation is requested before the result is returned.</exception>
    /// <remarks>This does not select a sibling animation, establish anatomy or bypass the loader's own-animation checks.</remarks>
    public static GamAnimationBinding? FindVerifiedIdle(string modelPath, SourceReadFingerprint? content = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        cancellationToken.ThrowIfCancellationRequested();
        return VerifyIdleCandidate(IdleCandidate(modelPath), content, cancellationToken);
    }

    /// <summary>Finds a registered IDLE source for a selected model through exact authored class membership.</summary>
    /// <param name="modelPath">The selected model directly inside its installation's grn directory.</param>
    /// <param name="content">Optional transcript receiving the exact executable bytes used to verify the registration.</param>
    /// <param name="cancellationToken">Cancellation checked during evidence reading and around matching and hashing.</param>
    /// <returns>The unique verified class registration, or null for absent, ambiguous, same-file or changed evidence.</returns>
    /// <remarks>Only GrnFiles membership and verified IDLE registrations establish this association. The heuristic
    /// Grn property, neighboring filenames and other installations cannot supply a clip. Model and animation
    /// decoding remain the caller's responsibility.</remarks>
    /// <exception cref="OperationCanceledException">Cancellation is requested before the result is returned.</exception>
    public static GamAnimationBinding? FindVerifiedIdleForModel(string modelPath, SourceReadFingerprint? content = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        cancellationToken.ThrowIfCancellationRequested();
        return VerifyIdleCandidate(IdleForModelCandidate(modelPath, Negatron.Value.Entries), content, cancellationToken);
    }

    /// <summary>Reads the identified executable once with a fixed revision-sized buffer before verifying a candidate.</summary>
    /// <param name="candidate">The installation-local registration, or null when matching found no unique candidate.</param>
    /// <param name="content">Optional exact-read transcript.</param>
    /// <param name="cancellationToken">Cancellation checked between bounded read chunks and around hashing.</param>
    /// <returns>The candidate only when the observed executable matches its verified revision.</returns>
    private static GamAnimationBinding? VerifyIdleCandidate(GamAnimationBinding? candidate, SourceReadFingerprint? content,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (candidate is null) return null;
        try
        {
            content?.ThrowIfCancellationRequested();
            using var executable = new FileStream(candidate.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var expectedLength = Negatron.Value.ExecutableLength!.Value;
            if (executable.Length != expectedLength) return null;
            var evidence = new byte[checked((int)expectedLength)];
            for (var offset = 0; offset < evidence.Length;)
            {
                cancellationToken.ThrowIfCancellationRequested();
                content?.ThrowIfCancellationRequested();
                var count = Math.Min(64 * 1024, evidence.Length - offset);
                executable.ReadExactly(evidence.AsSpan(offset, count));
                offset += count;
            }
            if (executable.ReadByte() != -1) return null;
            content?.Record(Path.GetFullPath(candidate.ExecutablePath), evidence);
            cancellationToken.ThrowIfCancellationRequested();
            var hash = SHA256.HashData(evidence);
            cancellationToken.ThrowIfCancellationRequested();
            return HasVerifiedDigest(candidate, hash) ? candidate : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Matches an already observed executable digest against the selected source's exact catalog role.</summary>
    /// <param name="modelPath">The source path retaining its containing installation and grn-directory identity.</param>
    /// <param name="executableSha256">SHA-256 of that installation's executable bytes.</param>
    /// <returns>The independently verified role, or null when the source or executable differs.</returns>
    internal static GamAnimationBinding? MatchVerifiedIdle(string modelPath, ReadOnlySpan<byte> executableSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        var candidate = IdleCandidate(modelPath);
        return candidate is not null && HasVerifiedDigest(candidate, executableSha256) ? candidate : null;
    }

    /// <summary>Matches a model's exact authored membership against an already observed executable digest.</summary>
    /// <param name="modelPath">The model occurrence within its own installation's grn directory.</param>
    /// <param name="executableSha256">SHA-256 of the containing installation's observed executable bytes.</param>
    /// <param name="entries">Optional isolated catalog entries; null uses the embedded verified catalog.</param>
    /// <returns>The unique verified registered IDLE, or null when any required evidence is absent or ambiguous.</returns>
    internal static GamAnimationBinding? MatchVerifiedIdleForModel(string modelPath, ReadOnlySpan<byte> executableSha256,
        IEnumerable<GamClassEntry>? entries = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        var candidate = IdleForModelCandidate(modelPath, entries ?? Negatron.Value.Entries);
        return candidate is not null && HasVerifiedDigest(candidate, executableSha256) ? candidate : null;
    }

    /// <summary>Finds an unverified source-local candidate from exact authored model membership without opening any file.</summary>
    /// <param name="relativeModelPath">Canonical path ending in grn and its direct model child.</param>
    /// <param name="entries">Optional isolated class registrations; null uses the embedded catalog.</param>
    /// <returns>A candidate with a source-relative executable path, or null for unsafe, unrelated or ambiguous membership.</returns>
    /// <remarks>The candidate is only evidence lookup metadata. Its executable digest must be verified before selecting an idle.</remarks>
    internal static GamAnimationBinding? GetSourceModelIdleCandidate(string relativeModelPath,
        IEnumerable<GamClassEntry>? entries = null)
    {
        if (!SourceRelativeFilePath.TryNormalize(relativeModelPath, out var path)) return null;
        var separator = path.LastIndexOf('/');
        if (separator < 0) return null;
        var directory = path[..separator];
        var parent = directory.LastIndexOf('/');
        if (!directory[(parent + 1)..].Equals("grn", StringComparison.OrdinalIgnoreCase)) return null;
        var name = path[(separator + 1)..];
        if (!name.EndsWith(".grn", StringComparison.OrdinalIgnoreCase)) return null;
        var prefix = parent < 0 ? string.Empty : directory[..(parent + 1)];
        return MatchModelMembership(name, prefix + Negatron.Value.Executable, entries ?? Negatron.Value.Entries);
    }

    /// <summary>Verifies source-relative model membership against the digest of the same source's executable.</summary>
    /// <param name="relativeModelPath">The exact model path inside the retained catalog.</param>
    /// <param name="executableSha256">The complete SHA-256 digest observed from the candidate's executable occurrence.</param>
    /// <param name="entries">Optional isolated class registrations; null uses the embedded catalog.</param>
    /// <returns>The verified source-local registration, or null when membership or revision is not admitted.</returns>
    internal static GamAnimationBinding? MatchVerifiedIdleForSourceModel(string relativeModelPath,
        ReadOnlySpan<byte> executableSha256, IEnumerable<GamClassEntry>? entries = null)
    {
        var candidate = GetSourceModelIdleCandidate(relativeModelPath, entries);
        return candidate is not null && HasVerifiedDigest(candidate, executableSha256) ? candidate : null;
    }

    /// <summary>Checks the exact digest without retaining evidence bytes or treating a partial hash as a revision.</summary>
    /// <param name="candidate">The catalog's immutable registration and revision evidence.</param>
    /// <param name="digest">The observed full SHA-256 digest.</param>
    /// <returns>Whether the supplied digest identifies the verified executable revision.</returns>
    private static bool HasVerifiedDigest(GamAnimationBinding candidate, ReadOnlySpan<byte> digest) =>
        digest.Length == 32 && string.Equals(Convert.ToHexString(digest), candidate.ExecutableSha256,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Finds a unique registered IDLE through exact model filename membership without decoding either source.</summary>
    /// <param name="modelPath">The selected model in a direct grn child of its installation.</param>
    /// <param name="entries">The class catalog whose authored GrnFiles lists supply membership.</param>
    /// <returns>The candidate with local evidence identity, or null for missing or ambiguous associations.</returns>
    private static GamAnimationBinding? IdleForModelCandidate(string modelPath, IEnumerable<GamClassEntry> entries)
    {
        var model = new FileInfo(Path.GetFullPath(modelPath));
        var directory = model.Directory;
        if (directory?.Parent is not { } install ||
            !string.Equals(directory.Name, "grn", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(model.Extension, ".grn", StringComparison.OrdinalIgnoreCase)) return null;
        return MatchModelMembership(model.Name, Path.Combine(install.FullName, Negatron.Value.Executable), entries);
    }

    /// <summary>Applies one exact membership and role policy to physical and source-relative model identities.</summary>
    /// <param name="modelName">The admitted direct model filename.</param>
    /// <param name="executablePath">The caller's physical or source-relative executable identity.</param>
    /// <param name="entries">The class catalog whose authored lists supply model membership.</param>
    /// <returns>The unique verified catalog declaration, whose actual executable bytes still require verification.</returns>
    private static GamAnimationBinding? MatchModelMembership(string modelName, string executablePath,
        IEnumerable<GamClassEntry> entries)
    {
        var table = Negatron.Value;
        if (table.ExecutableSha256 is not { Length: 64 } revision || table.ExecutableLength is not > 0) return null;
        GamAnimationBinding? result = null;
        foreach (var entry in entries)
        {
            if (entry.GrnFiles?.Any(file => string.Equals(file, modelName, StringComparison.OrdinalIgnoreCase)) != true)
                continue;
            foreach (var registration in entry.AnimationRegistrations ?? [])
            {
                if (!registration.Verified || registration.Tag != "IDLE") continue;
                if (string.Equals(registration.File, modelName, StringComparison.OrdinalIgnoreCase)) return null;
                if (!string.Equals(Path.GetExtension(registration.File), ".grn", StringComparison.OrdinalIgnoreCase) ||
                    registration.File.IndexOfAny(['/', '\\', ':']) >= 0) continue;
                if (result is not null) return null;
                result = new GamAnimationBinding(table.Game, entry.Code, entry.Class, registration,
                    table.Executable, executablePath, revision);
            }
        }
        return result;
    }

    /// <summary>Finds a unique verified registration for the selected file without reading or substituting model bytes.</summary>
    /// <param name="modelPath">The source occurrence to match against an exact grn child of its installation.</param>
    /// <returns>The candidate with its installation-local evidence path, or null for unknown or ambiguous roles.</returns>
    private static GamAnimationBinding? IdleCandidate(string modelPath)
    {
        var model = new FileInfo(Path.GetFullPath(modelPath));
        var directory = model.Directory;
        if (directory?.Parent is not { } install ||
            !string.Equals(directory.Name, "grn", StringComparison.OrdinalIgnoreCase)) return null;
        var table = Negatron.Value;
        if (table.ExecutableSha256 is not { Length: 64 } revision || table.ExecutableLength is not > 0) return null;
        GamAnimationBinding? result = null;
        foreach (var entry in table.Entries)
        {
            foreach (var registration in entry.AnimationRegistrations ?? [])
            {
                if (!registration.Verified || registration.Tag != "IDLE" ||
                    !string.Equals(registration.File, model.Name, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(Path.GetExtension(registration.File), ".grn", StringComparison.OrdinalIgnoreCase)) continue;
                if (result is not null) return null;
                result = new GamAnimationBinding(table.Game, entry.Code, entry.Class, registration,
                    table.Executable, Path.Combine(install.FullName, table.Executable), revision);
            }
        }
        return result;
    }

    /// <summary>All known classes.</summary>
    public IReadOnlyCollection<GamClassEntry> Entries => _byCode.Values;

    /// <summary>The table for the game a file belongs to.</summary>
    public static GamClassTable ForFile(string path)
    {
        return For(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
    }

    /// <summary>
    ///     The table for the game installed at or above a directory.
    /// </summary>
    /// <remarks>
    ///     The executable settles it, so the walk looks for one. A staged copy that holds only the data
    ///     directories still identifies itself: only the sequel ships <c>grn/</c>, because only the
    ///     sequel uses Granny. Anything else is read as the first game, which is what every caller
    ///     assumed before the sequel was supported.
    /// </remarks>
    public static GamClassTable For(string directory)
    {
        return ByRoot.GetOrAdd(Path.GetFullPath(directory), static resolved => Detect(resolved));
    }

    /// <summary>Looks a class up by its <c>.gam</c> fourCC.</summary>
    public GamClassEntry? Find(string code)
    {
        return _byCode.TryGetValue(code, out var entry) ? entry : null;
    }

    /// <summary>
    ///     Whether the class's instances are editor markers the running game hides. See
    ///     <see cref="GamClassEntry.EditorOnly" />.
    /// </summary>
    public bool IsEditorOnly(string code)
    {
        return Find(code)?.EditorOnly == true;
    }

    /// <summary>
    ///     The sky container a level's loader picks, or <see langword="null" /> for interiors.
    /// </summary>
    /// <remarks>
    ///     The three-way loaders switch on the SCENE story counter (below 250 day, 250–319 dusk, 320+
    ///     night; getter <c>0x44df50</c> in the first game, <c>0x483bf0</c> in the sequel). The table
    ///     carries their daytime default, except <c>level4c</c>, whose content is gated 460–480 so only
    ///     its night arm ever runs. Interiors and the VR rooms load no sky at all.
    /// </remarks>
    public string? SkyFor(string levelStem)
    {
        return _levelSkies.TryGetValue(levelStem, out var sky) ? sky : null;
    }

    /// <summary>
    ///     Whether a container is one of the skies a level loader picks, by file name or stem. These
    ///     are drawn around the camera rather than standing in the world, so they are not levels.
    /// </summary>
    public bool IsSkyContainer(string fileNameOrStem)
    {
        return _levelSkies.Values.Any(sky =>
            string.Equals(sky, fileNameOrStem, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(
                Path.GetFileNameWithoutExtension(sky),
                Path.GetFileNameWithoutExtension(fileNameOrStem),
                StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     The entity-file stems whose loader opens this container, in file-name order. Empty when the
    ///     table records no loader for it, which is every level of the first game — there the entity
    ///     file simply shares the container's name.
    /// </summary>
    public IReadOnlyList<string> EntityStemsFor(string containerFileNameOrStem)
    {
        var stem = Path.GetFileNameWithoutExtension(containerFileNameOrStem);

        return _levelContainers
            .Where(pair => string.Equals(
                Path.GetFileNameWithoutExtension(pair.Value), stem, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Key)
            .OrderBy(static key => key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    ///     The container file named by one entity file's loader, or <see langword="null" /> when this
    ///     game uses the first game's implicit same-stem convention.
    /// </summary>
    public string? ContainerForEntity(string entityFileNameOrStem)
    {
        var stem = Path.GetFileNameWithoutExtension(entityFileNameOrStem);
        return _levelContainers.TryGetValue(stem, out var container) ? container : null;
    }

    private static GamClassTable Detect(string directory)
    {
        var current = new DirectoryInfo(directory);

        // Four levels is the deepest a caller starts below an install: a container in omt/ opened
        // from a disc image staged under its own folder.
        for (var depth = 0; depth < 4 && current is not null; depth++, current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "Neutron2.exe")))
            {
                return Negatron.Value;
            }

            if (File.Exists(Path.Combine(current.FullName, "Neutron.exe")))
            {
                return BoyGenius.Value;
            }

            if (Directory.Exists(Path.Combine(current.FullName, "grn")))
            {
                return Negatron.Value;
            }
        }

        return BoyGenius.Value;
    }

    private static GamClassTable Load(string resource, GamGame game)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
                           ?? throw new InvalidOperationException($"Embedded resource {resource} is missing.");
        var data = JsonSerializer.Deserialize(stream, GamClassTableContext.Default.GamClassData)
                   ?? throw new InvalidOperationException($"Embedded resource {resource} is empty.");

        return new GamClassTable(data, game);
    }
}
