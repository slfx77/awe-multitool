namespace AweMultitool.Core.Formats.Level;

/// <summary>One parsed <c>.gam</c> in a <see cref="GamScriptCatalog"/>.</summary>
public sealed class GamScriptLevel
{
    public required string Path { get; init; }

    /// <summary>File name with extension, e.g. <c>Level1.gam</c>.</summary>
    public required string FileName { get; init; }

    /// <summary>File name without extension, e.g. <c>Level1</c>.</summary>
    public required string Stem { get; init; }

    /// <summary>
    /// The containing directory. Levels sharing it belong to the same install, which is what
    /// resolution prefers when a scanned root spans more than one game.
    /// </summary>
    public required string DirectoryPath { get; init; }

    public required GamLevel Level { get; init; }
}

/// <summary>What a reference's value turned out to name.</summary>
public enum GamScriptTargetKind
{
    /// <summary>An entity row in a level's data — the normal, navigable case.</summary>
    Entity,

    /// <summary>
    /// A class the engine constructs itself, so no <c>.gam</c> row can ever hold the tag. The
    /// wiring is live at runtime; only the data-side lookup comes up empty.
    /// </summary>
    CodeSpawned,

    /// <summary>
    /// A suspected engine keyword in <c>default</c>'s family rather than a tag. Unverified: the
    /// patrol lookup has not been disassembled to confirm it.
    /// </summary>
    Keyword,

    /// <summary>Nothing: a typo, a rename that missed this reference, or cut content.</summary>
    Dangling,
}

/// <summary>
/// One scripted connection: a property on one entity naming another entity's tag.
/// </summary>
public sealed record GamScriptLink
{
    public required GamScriptLevel SourceLevel { get; init; }

    public required int SourceIndex { get; init; }

    public required GamObject Source { get; init; }

    /// <summary>The property carrying the reference, e.g. <c>ToggleObject</c>.</summary>
    public required string Property { get; init; }

    /// <summary>The tag as the designer wrote it, case and all.</summary>
    public required string TargetTag { get; init; }

    /// <summary>The level the tag resolved in, or <see langword="null"/> when it resolved nowhere.</summary>
    public GamScriptLevel? TargetLevel { get; init; }

    public int TargetIndex { get; init; } = -1;

    public GamObject? Target { get; init; }

    /// <summary>
    /// When the reference resolved outside its own level, how many <i>other</i> levels also hold the
    /// tag — a warning that the pick between them is this catalogue's convention, not the data's.
    /// </summary>
    public int OtherCandidateLevels { get; init; }

    /// <summary>What the tag names: a data row, a code-spawned class, a keyword, or nothing.</summary>
    public GamScriptTargetKind Kind { get; init; } = GamScriptTargetKind.Dangling;

    /// <summary>For <see cref="GamScriptTargetKind.CodeSpawned"/>, the C++ class the tag names.</summary>
    public string? CodeSpawnedClass { get; init; }

    public bool IsResolved => Target is not null;

    public bool IsCrossLevel => IsResolved && !ReferenceEquals(TargetLevel, SourceLevel);
}

/// <summary>
/// Every <c>.gam</c> under a folder, indexed by the properties that wire entities together — the
/// trigger chains, patrol routes, camera sequences and activation links that make up the game's
/// scripting layer.
/// </summary>
/// <remarks>
/// <para>
/// Tag matching is case-insensitive throughout: the corpus references <c>JIM1</c> as <c>Jim1</c> and
/// <c>jim1</c> in the same files, and the engine's own lookups tolerate it.
/// </para>
/// <para>
/// A reference resolves in its own level first — the engine has one level loaded, so that is the
/// only lookup it ever performs. A tag its level does not hold is tried against the level the
/// object's own <c>LevelName</c> property names (the door/load idiom: <c>LevelName level2b.gam</c>
/// beside <c>StartPoint startlv2b</c>), then against other levels in file-name order — same
/// directory first, because a scanned root spanning several installs holds the same tags in every
/// game, and a link must stay inside its own. Those cross-level fallbacks describe editor intent,
/// not engine behaviour.
/// </para>
/// </remarks>
public sealed class GamScriptCatalog
{
    /// <summary>
    /// The text properties whose values name entity tags, established by a corpus census over both
    /// generation-one games: these carry the values that match tags, while the look-alikes they
    /// exclude — <c>TargetAnim0</c>–<c>7</c>, <c>WaitAnim</c>, <c>RequiredTask</c>, <c>SoundName</c>,
    /// the sequel's <c>…Animation</c> family — carry animation clip, sound or task names instead.
    /// </summary>
    /// <remarks>
    /// One vocabulary serves both games. The sets barely overlap in practice — the sequel never uses
    /// <c>NextButton</c> or <c>SwitchObject</c>, and the first game has none of the twelve names the
    /// sequel added — so a union costs nothing and keeps one rule to reason about.
    /// </remarks>
    private static readonly HashSet<string> ReferenceProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        // Trigger and activation chains.
        "ActivateBy", "ActivateButton", "ActivateObject",
        "ActivateObject0", "ActivateObject1", "ActivateObject2", "ActivateObject3", "ActivateObject4",
        "CallObjectTag", "Next", "NextButton", "NextTrigger", "PickupLink", "StartTrigger",
        "SwitchObject", "ToggleObject",
        "TalkTrigger0", "TalkTrigger1", "TalkTrigger2", "TalkTrigger3", "TalkTrigger4",

        // Camera sequences.
        "CameraTarget",
        "CameraTarget0", "CameraTarget1", "CameraTarget2", "CameraTarget3",
        "CameraTarget4", "CameraTarget5", "CameraTarget6", "CameraTarget7",

        // AI movement and attention.
        "AINewPos", "AIPatrol", "AITarget", "FaceObject", "IsA", "NextPatrolPoint",
        "PatrolPoint", "PlayerControlled", "StartPoint", "TargetName",

        // Added by Jimmy Neutron vs. Jimmy Negatron. Every one resolves at 80% or better against
        // its own level's tags, which is what separates them from the sequel's many name-valued
        // properties that resolve at nothing: SoundName (1%), AIAnim (0.6%), FogSound (0%).
        "ActivateWhenShot", "AIAttachObj", "AIDetachObj", "AttachObj", "AttachTo",
        "DefaultTo", "DestObj", "DisableHelp", "LinkedTag", "ResetTrigger",
        "SendGoddardTo", "StartObj",
    };

    /// <summary>
    /// Reference values that name engine-constructed classes rather than entity rows. Goddard is
    /// spawned in code — <c>C3DGoddard</c>'s constructor is at <c>0x41c9c0</c>, one of the three
    /// "load only one" classes — and no <c>.gam</c> row places him, so the 39 references to him
    /// are live wiring that no data-side lookup can see.
    /// </summary>
    private static readonly Dictionary<string, string> CodeSpawnedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["c3dgoddard"] = "C3DGoddard",
    };

    private static readonly GamScriptLink[] NoLinks = [];

    private readonly Dictionary<(int Level, int Index), List<GamScriptLink>> _outgoing;
    private readonly Dictionary<(int Level, int Index), List<GamScriptLink>> _incoming;
    private readonly Dictionary<GamScriptLevel, int> _levelIndices;

    private GamScriptCatalog(List<GamScriptLevel> levels, List<string> failures)
    {
        Levels = levels;
        Failures = failures;
        _levelIndices = new Dictionary<GamScriptLevel, int>(levels.Count);
        for (var i = 0; i < levels.Count; i++)
        {
            _levelIndices[levels[i]] = i;
        }

        _outgoing = [];
        _incoming = [];
        Links = BuildLinks();
    }

    /// <summary>Parsed levels, in file-name order.</summary>
    public IReadOnlyList<GamScriptLevel> Levels { get; }

    /// <summary>One message per file that would not parse.</summary>
    public IReadOnlyList<string> Failures { get; }

    /// <summary>Every reference in every level, resolved where possible.</summary>
    public IReadOnlyList<GamScriptLink> Links { get; }

    public static GamScriptCatalog Load(string root, CancellationToken cancellationToken = default)
    {
        // IgnoreInaccessible: the classic SearchOption overload throws on the first unreadable
        // subdirectory, which would turn one denied folder into an empty catalogue.
        var files = Directory.GetFiles(root, "*.gam", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive,
        });

        // File name first for a readable listing; full path as the tie-break, because Array.Sort is
        // unstable and a root holding two installs has two of every Level1.gam — without a total
        // order, which copy resolves first would change between runs.
        Array.Sort(files, static (a, b) =>
        {
            var byName = string.Compare(
                System.IO.Path.GetFileName(a), System.IO.Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);

            return byName != 0 ? byName : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        });

        var levels = new List<GamScriptLevel>(files.Length);
        var failures = new List<string>();

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fileName = System.IO.Path.GetFileName(file);

            try
            {
                var level = GamFile.Parse(File.ReadAllBytes(file), fileName);
                levels.Add(new GamScriptLevel
                {
                    Path = file,
                    FileName = fileName,
                    Stem = System.IO.Path.GetFileNameWithoutExtension(file),
                    DirectoryPath = System.IO.Path.GetDirectoryName(file) ?? "",
                    Level = level,
                });
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                failures.Add($"{fileName}: {ex.Message}");
            }
        }

        return new GamScriptCatalog(levels, failures);
    }

    /// <summary>References this entity makes, in property order.</summary>
    public IReadOnlyList<GamScriptLink> OutgoingFrom(GamScriptLevel level, int objectIndex) =>
        _outgoing.GetValueOrDefault((_levelIndices[level], objectIndex)) ?? (IReadOnlyList<GamScriptLink>)NoLinks;

    /// <summary>References made to this entity, from its own level and others.</summary>
    public IReadOnlyList<GamScriptLink> IncomingTo(GamScriptLevel level, int objectIndex) =>
        _incoming.GetValueOrDefault((_levelIndices[level], objectIndex)) ?? (IReadOnlyList<GamScriptLink>)NoLinks;

    /// <summary>
    /// Finds a level by file name or stem, e.g. <c>level2b.gam</c> or <c>level2b</c>. With
    /// <paramref name="near"/>, a level in the same directory wins over a same-named one from
    /// another install.
    /// </summary>
    public GamScriptLevel? FindLevel(string? nameOrStem, GamScriptLevel? near = null)
    {
        if (string.IsNullOrWhiteSpace(nameOrStem))
        {
            return null;
        }

        var stem = System.IO.Path.GetFileNameWithoutExtension(nameOrStem);
        GamScriptLevel? anywhere = null;

        foreach (var entry in Levels)
        {
            if (!string.Equals(entry.Stem, stem, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (near is not null && SameDirectory(entry, near))
            {
                return entry;
            }

            anywhere ??= entry;
        }

        return anywhere;
    }

    /// <summary>Whether a property's value names another entity.</summary>
    public static bool IsReferenceProperty(string name) => ReferenceProperties.Contains(name);

    /// <summary>
    /// Whether a reference value means "no target": empty, <c>none</c>, <c>NULL</c>, or
    /// <c>default</c>. These are designer placeholders, not dangling references, so they are not
    /// links at all. <c>default</c> is <c>NextTrigger</c>'s "chain ends here" — it appears 122
    /// times, always on that property, and no entity in the game carries it as a tag.
    /// </summary>
    public static bool IsSentinel(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        value.Equals("none", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("null", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("default", StringComparison.OrdinalIgnoreCase);

    private List<GamScriptLink> BuildLinks()
    {
        // First entity per tag per level: the same lookup order a linear engine-side search gives.
        var tagIndices = new Dictionary<string, int>[Levels.Count];
        for (var i = 0; i < Levels.Count; i++)
        {
            var byTag = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var objects = Levels[i].Level.Objects;
            for (var j = 0; j < objects.Count; j++)
            {
                byTag.TryAdd(objects[j].Tag, j);
            }

            tagIndices[i] = byTag;
        }

        var links = new List<GamScriptLink>();
        for (var i = 0; i < Levels.Count; i++)
        {
            var objects = Levels[i].Level.Objects;
            for (var j = 0; j < objects.Count; j++)
            {
                CollectObjectLinks(links, tagIndices, i, j);
            }
        }

        return links;
    }

    private void CollectObjectLinks(
        List<GamScriptLink> links, Dictionary<string, int>[] tagIndices, int levelIndex, int objectIndex)
    {
        var entity = Levels[levelIndex].Level.Objects[objectIndex];

        foreach (var property in entity.Properties)
        {
            if (property.Kind != GamValueKind.Text ||
                !IsReferenceProperty(property.Name) ||
                IsSentinel(property.Text))
            {
                continue;
            }

            var link = Resolve(tagIndices, levelIndex, objectIndex, entity, property.Name, property.Text!);
            links.Add(link);
            Add(_outgoing, (levelIndex, objectIndex), link);

            if (link.TargetLevel is { } target)
            {
                Add(_incoming, (_levelIndices[target], link.TargetIndex), link);
            }
        }
    }

    private GamScriptLink Resolve(
        Dictionary<string, int>[] tagIndices, int levelIndex, int objectIndex,
        GamObject entity, string property, string tag)
    {
        var link = new GamScriptLink
        {
            SourceLevel = Levels[levelIndex],
            SourceIndex = objectIndex,
            Source = entity,
            Property = property,
            TargetTag = tag,
        };

        // Own level first: the only lookup the running game can perform.
        if (tagIndices[levelIndex].TryGetValue(tag, out var ownIndex))
        {
            return Complete(link, levelIndex, ownIndex, 0);
        }

        // Then the level the object itself names — the door idiom pairs LevelName with a StartPoint
        // in the destination.
        var named = FindLevel(entity.GetText("LevelName"), Levels[levelIndex]);
        if (named is not null)
        {
            var namedIndex = _levelIndices[named];
            if (namedIndex != levelIndex && tagIndices[namedIndex].TryGetValue(tag, out var namedObject))
            {
                return Complete(link, namedIndex, namedObject,
                    CountCandidates(tagIndices, tag, levelIndex, namedIndex));
            }
        }

        // Then anywhere — but the same install first. A root spanning several staged games holds
        // the same tags in each, and a link must not cross into another game's world when its own
        // can answer.
        if (FindTagLevel(tagIndices, tag, levelIndex, sameInstallOnly: true) is { } sibling)
        {
            return Complete(link, sibling.Level, sibling.Index,
                CountCandidates(tagIndices, tag, levelIndex, sibling.Level));
        }

        if (FindTagLevel(tagIndices, tag, levelIndex, sameInstallOnly: false) is { } elsewhere)
        {
            return Complete(link, elsewhere.Level, elsewhere.Index,
                CountCandidates(tagIndices, tag, levelIndex, elsewhere.Level));
        }

        if (CodeSpawnedClasses.TryGetValue(tag, out var spawnedClass))
        {
            return link with { Kind = GamScriptTargetKind.CodeSpawned, CodeSpawnedClass = spawnedClass };
        }

        return IsSuspectedKeyword(property, tag)
            ? link with { Kind = GamScriptTargetKind.Keyword }
            : link;
    }

    /// <summary>
    /// Property/value pairs that look like engine keywords where a tag would go: patrol scripts use
    /// <c>SCAN</c>, <c>WAIT</c> and <c>FREEZE</c> as a <c>NextPatrolPoint</c>, one <c>AIPatrol</c>
    /// carries <c>turn</c>, and the sequel orders Goddard about with <c>wait</c> and <c>follow</c>.
    /// Suspected, not proven — no level holds these as tags, they read as verbs, and they sit in the
    /// same family as <c>default</c>, but the engine's patrol lookup has not been disassembled to
    /// confirm them. The sequel writes 120 of its 127 as a lower-case <c>wait</c>.
    /// </summary>
    private static bool IsSuspectedKeyword(string property, string value) =>
        (property.Equals("NextPatrolPoint", StringComparison.OrdinalIgnoreCase) &&
            IsOneOf(value, "SCAN", "WAIT", "FREEZE")) ||
        (property.Equals("SendGoddardTo", StringComparison.OrdinalIgnoreCase) &&
            IsOneOf(value, "wait", "follow")) ||
        (property.Equals("AIPatrol", StringComparison.OrdinalIgnoreCase) &&
            IsOneOf(value, "turn"));

    private static bool IsOneOf(string value, params ReadOnlySpan<string> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (value.Equals(candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The first other level holding the tag, in the catalogue's total order.</summary>
    private (int Level, int Index)? FindTagLevel(
        Dictionary<string, int>[] tagIndices, string tag, int sourceLevel, bool sameInstallOnly)
    {
        for (var i = 0; i < Levels.Count; i++)
        {
            if (i == sourceLevel ||
                (sameInstallOnly && !SameDirectory(Levels[i], Levels[sourceLevel])))
            {
                continue;
            }

            if (tagIndices[i].TryGetValue(tag, out var index))
            {
                return (i, index);
            }
        }

        return null;
    }

    private static bool SameDirectory(GamScriptLevel a, GamScriptLevel b) =>
        string.Equals(a.DirectoryPath, b.DirectoryPath, StringComparison.OrdinalIgnoreCase);

    private GamScriptLink Complete(GamScriptLink link, int targetLevel, int targetIndex, int otherCandidates) =>
        link with
        {
            Kind = GamScriptTargetKind.Entity,
            TargetLevel = Levels[targetLevel],
            TargetIndex = targetIndex,
            Target = Levels[targetLevel].Level.Objects[targetIndex],
            OtherCandidateLevels = otherCandidates,
        };

    private static int CountCandidates(
        Dictionary<string, int>[] tagIndices, string tag, int sourceLevel, int chosenLevel)
    {
        var count = 0;
        for (var i = 0; i < tagIndices.Length; i++)
        {
            if (i != sourceLevel && i != chosenLevel && tagIndices[i].ContainsKey(tag))
            {
                count++;
            }
        }

        return count;
    }

    private static void Add(
        Dictionary<(int Level, int Index), List<GamScriptLink>> map, (int, int) key, GamScriptLink link)
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = [];
            map[key] = list;
        }

        list.Add(link);
    }
}
