using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Tests.Core.Formats.Scene;

/// <summary>
///     Acceptance gates for the room compositor.
/// </summary>
/// <remarks>
///     Two of the three facts a composite depends on cannot be read off the format and were measured
///     instead — where a layer's X and Y anchor it, and which way the depth key runs. Both are pinned
///     here, because both had a plausible wrong answer that a static picture does not obviously betray.
/// </remarks>
public sealed class SceneCompositorTests(TestPaths paths)
{
    private const int ExpectedBattleForBikiniBottomRooms = 115;
    private const int ExpectedBattleForBikiniBottomLayers = 522;

    /// <summary>
    ///     The depth key runs ascending: a larger value is nearer the camera.
    /// </summary>
    /// <remarks>
    ///     This is the test that settles it, and it settles it physically rather than by inference. The
    ///     generation-3 rooms stack a sky out of <c>Elements\Skies\Backgrounds</c> behind the scene's
    ///     own backdrop, and a sky cannot be anything but the backmost thing in a room. So wherever a
    ///     scene holds both, the sky must come first in draw order — which it only does when the key is
    ///     read ascending. Composited the other way the sky is drawn last and buries the whole room.
    /// </remarks>
    [CorpusFact]
    public void TheSkyIsAlwaysDrawnBehindTheSceneItBelongsTo()
    {
        var build = paths.Build(AweGame.Movie);
        Assert.SkipWhen(build is null, "The SpongeBob SquarePants Movie is not staged.");

        var checkedScenes = 0;

        foreach (var file in build!.SceneFiles)
        {
            var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            var order = SceneBody.InDrawOrder(scene);

            var sky = FirstIndex(order, body => IsUnder(body.Art, @"Elements\Skies\Backgrounds"));
            var backdrop = FirstIndex(order, body =>
                IsUnder(body.Art, @"Scenes\") &&
                body.Art.Contains(@"\Backgrounds\", StringComparison.OrdinalIgnoreCase));

            if (sky < 0 || backdrop < 0)
            {
                continue;
            }

            checkedScenes++;
            Assert.True(
                sky < backdrop,
                $"{scene.Name}: the sky is drawn at position {sky} and the scene's own backdrop at " +
                $"{backdrop}, so the sky would cover it.");
        }

        Assert.True(checkedScenes >= 20, $"only {checkedScenes} scenes carried both a sky and a backdrop.");
    }

    /// <summary>
    ///     Reversing the key really does change the picture, in rooms where layers overlap.
    /// </summary>
    /// <remarks>
    ///     Without this the test above could pass against a compositor that ignored the order entirely.
    ///     It also records the shape of the corpus: most rooms lay their layers out side by side and
    ///     look identical whichever way they are stacked, so a handful of overlapping rooms carry the
    ///     whole of the evidence.
    /// </remarks>
    [CorpusFact]
    public void TheDepthOrderChangesRoomsWhoseLayersOverlap()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipWhen(build is null, "Battle for Bikini Bottom is not staged.");

        var differing = 0;

        foreach (var file in build!.SceneFiles)
        {
            var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            var entry = Entry(build, file, scene);
            using var art = SceneArtLibrary.ForScene(entry, build.InstalledDir);

            var ascending = SceneCompositor.Render(scene, art, cancellationToken: TestContext.Current.CancellationToken);
            var descending = SceneCompositor.Render(scene, art, SceneDepthOrder.SmallestInFront, cancellationToken: TestContext.Current.CancellationToken);

            if (!ascending.Image.Rgba.AsSpan().SequenceEqual(descending.Image.Rgba))
            {
                differing++;
            }
        }

        Assert.True(differing >= 15, $"only {differing} rooms changed with the depth order reversed.");
    }

    /// <summary>
    ///     A generation-2 room composites to exactly the size of the canvas named <c>background</c>.
    /// </summary>
    [CorpusFact]
    public void EveryGeneration2RoomIsTheSizeOfItsOwnBackdrop()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipWhen(build is null, "Battle for Bikini Bottom is not staged.");

        var rooms = 0;
        var drawn = 0;

        foreach (var file in build!.SceneFiles)
        {
            var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            var entry = Entry(build, file, scene);
            if (entry.ArtContainer is null)
            {
                continue;
            }

            using var art = SceneArtLibrary.ForScene(entry, build.InstalledDir);
            var backdrop = art.Background;
            Assert.NotNull(backdrop);

            var composite = SceneCompositor.Render(scene, art, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(composite.HasBackground);
            Assert.Equal(backdrop!.Width, composite.Image.Width);
            Assert.Equal(backdrop.Height, composite.Image.Height);

            rooms++;
            drawn += composite.Drawn;
        }

        Assert.Equal(ExpectedBattleForBikiniBottomRooms, rooms);
        Assert.Equal(ExpectedBattleForBikiniBottomLayers, drawn);
    }

    /// <summary>
    ///     Generation 3 finds every piece of art its bodies name but one, by path rather than by canvas
    ///     name.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The extension has to be retried to make this hold: the records name what the artist exported,
    ///         <c>.tga</c> and <c>.jpg</c>, while the disc ships the <c>.sba</c> and <c>.sbg</c> the
    ///         installer renamed them to.
    ///     </para>
    ///     <para>
    ///         The single exception is the game's, not the reader's. <c>Chapter2b.sb4</c>'s loading screen
    ///         names <c>Elements\Interface\Loading\Backgrounds\Chapter02a.jpg</c>, and that directory ships
    ///         <c>Chapter02.sbg</c> and <c>Chapter02b.sbg</c> but nothing called <c>Chapter02a</c> under any
    ///         extension at all. It is pinned rather than forbidden so that a second one would fail here.
    ///     </para>
    /// </remarks>
    [CorpusFact]
    public void EveryGeneration3PathResolvesToArtOnDisc()
    {
        var build = paths.Build(AweGame.Movie);
        Assert.SkipWhen(build is null, "The SpongeBob SquarePants Movie is not staged.");

        var named = 0;
        var missing = new List<string>();

        foreach (var file in build!.SceneFiles)
        {
            var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            using var art = SceneArtLibrary.ForScene(Entry(build, file, scene), build.InstalledDir);

            foreach (var body in SceneBody.InDrawOrder(scene).Where(body => body.Art.Length > 0))
            {
                named++;
                if (art.Resolve(body.Art) is null)
                {
                    missing.Add($"{scene.Name}: {body.Art}");
                }
            }
        }

        Assert.True(named >= 500, $"only {named} bodies named any art.");
        Assert.Equal(
            [@"Chapter2b.sb4: Elements\Interface\Loading\Backgrounds\Chapter02a.jpg"],
            missing);
    }

    /// <summary>
    ///     Compositing is destructive of nothing: every layer lands inside the room it belongs to, so a
    ///     composite is never wholly blank where the backdrop was opaque.
    /// </summary>
    [CorpusFact]
    public void ACompositedRoomKeepsItsBackdropWhereNoLayerCoversIt()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipWhen(build is null, "Battle for Bikini Bottom is not staged.");

        var file = build!.SceneFiles.First(path =>
            Path.GetFileNameWithoutExtension(path).Equals("bbmgc01", StringComparison.OrdinalIgnoreCase));
        var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
        using var art = SceneArtLibrary.ForScene(Entry(build, file, scene), build.InstalledDir);

        var backdrop = art.Background!;
        var composite = SceneCompositor.Render(scene, art, cancellationToken: TestContext.Current.CancellationToken);

        var opaque = 0;
        for (var i = 3; i < composite.Image.Rgba.Length; i += 4)
        {
            if (composite.Image.Rgba[i] == 255)
            {
                opaque++;
            }
        }

        // The backdrop is opaque everywhere, and nothing drawn over it can make a pixel transparent.
        Assert.Equal(backdrop.Width * backdrop.Height, opaque);
    }

    /// <summary>The options overload is exactly the canonical compositor until a filter is set.</summary>
    [CorpusFact]
    public void DefaultOptionsPreserveTheCanonicalComposite()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipWhen(build is null, "Battle for Bikini Bottom is not staged.");

        var (scene, art) = LoadScene(build!, "bbmgc01");
        using var artLifetime = art;
        var canonical = SceneCompositor.Render(scene, art, cancellationToken: TestContext.Current.CancellationToken);
        var explicitDefaults = SceneCompositor.Render(scene, art, new SceneCompositorOptions(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(canonical.Image.Width, explicitDefaults.Image.Width);
        Assert.Equal(canonical.Image.Height, explicitDefaults.Image.Height);
        Assert.Equal(canonical.HasBackground, explicitDefaults.HasBackground);
        Assert.Equal(
            canonical.Placements.Select(placement => placement.Body.Record.Offset),
            explicitDefaults.Placements.Select(placement => placement.Body.Record.Offset));
        Assert.True(canonical.Image.Rgba.AsSpan().SequenceEqual(explicitDefaults.Image.Rgba));
    }

    /// <summary>
    ///     Selecting one body changes only what is drawn: the backdrop-sized coordinate system remains
    ///     canonical and the requested source record is the sole placement.
    /// </summary>
    [CorpusFact]
    public void BodyFilteringUsesRecordOffsetsWithoutResizingTheRoom()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipWhen(build is null, "Battle for Bikini Bottom is not staged.");

        var (scene, art) = LoadScene(build!, "bbmgc01");
        using var artLifetime = art;
        var bodies = SceneBody.InDrawOrder(scene);
        var shown = bodies.First(body =>
            body.Art.Equals("oil01", StringComparison.OrdinalIgnoreCase));
        var canonical = SceneCompositor.Render(scene, art, cancellationToken: TestContext.Current.CancellationToken);
        var filtered = SceneCompositor.Render(scene, art, new SceneCompositorOptions
        {
            IncludeBackground = false,
            IncludedBodyOffsets = new HashSet<int> { shown.Record.Offset }
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((canonical.Image.Width, canonical.Image.Height),
            (filtered.Image.Width, filtered.Image.Height));
        Assert.Equal(shown.Record.Offset, Assert.Single(filtered.Placements).Body.Record.Offset);
        Assert.Equal(1, filtered.Drawn);
        Assert.True(HasVisiblePixel(filtered.Image));
    }

    /// <summary>The backdrop is independently selectable and never defines a new canvas size.</summary>
    [CorpusFact]
    public void BackgroundCanBeHiddenWithoutResizingTheRoom()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipWhen(build is null, "Battle for Bikini Bottom is not staged.");

        var (scene, art) = LoadScene(build!, "bbmgc01");
        using var artLifetime = art;
        var canonical = SceneCompositor.Render(scene, art, cancellationToken: TestContext.Current.CancellationToken);
        var empty = SceneCompositor.Render(scene, art, new SceneCompositorOptions
        {
            IncludeBackground = false,
            IncludedBodyOffsets = new HashSet<int>()
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(canonical.HasBackground);
        Assert.False(empty.HasBackground);
        Assert.Equal((canonical.Image.Width, canonical.Image.Height),
            (empty.Image.Width, empty.Image.Height));
        Assert.Equal(0, empty.Drawn);
        Assert.Empty(empty.Placements);
        Assert.True(Array.TrueForAll(empty.Image.Rgba, value => value == 0));
    }

    /// <summary>
    ///     Duplicate art names are independent placements, so selection cannot be keyed by the name.
    /// </summary>
    [CorpusFact]
    public void DuplicateNamedBodiesCanBeSelectedIndependentlyByRecordOffset()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipWhen(build is null, "Battle for Bikini Bottom is not staged.");

        var (scene, art) = LoadScene(build!, "bbmgc01");
        using var artLifetime = art;
        var duplicates = SceneBody.InDrawOrder(scene)
            .Where(body => body.Art.Equals("oil01", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.Equal(2, duplicates.Length);

        var first = SceneCompositor.Render(scene, art, new SceneCompositorOptions
        {
            IncludeBackground = false,
            IncludedBodyOffsets = new HashSet<int> { duplicates[0].Record.Offset }
        }, cancellationToken: TestContext.Current.CancellationToken);
        var second = SceneCompositor.Render(scene, art, new SceneCompositorOptions
        {
            IncludeBackground = false,
            IncludedBodyOffsets = new HashSet<int> { duplicates[1].Record.Offset }
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(duplicates[0].Record.Offset, Assert.Single(first.Placements).Body.Record.Offset);
        Assert.Equal(duplicates[1].Record.Offset, Assert.Single(second.Placements).Body.Record.Offset);
        Assert.NotEqual(
            (first.Placements[0].X, first.Placements[0].Y),
            (second.Placements[0].X, second.Placements[0].Y));
        Assert.False(first.Image.Rgba.AsSpan().SequenceEqual(second.Image.Rgba));
    }

    /// <summary>
    ///     An empty selection produces a transparent image, but generation 3 still measures its room
    ///     against the complete body set rather than collapsing to the compositor's 1×1 safety floor.
    /// </summary>
    [CorpusFact]
    public void EmptyGeneration3SelectionKeepsTheCanonicalRoomDimensions()
    {
        var build = paths.Build(AweGame.Movie);
        Assert.SkipWhen(build is null, "The SpongeBob SquarePants Movie is not staged.");

        var (scene, art) = LoadScene(build!, "rockmaze");
        using var artLifetime = art;
        var canonical = SceneCompositor.Render(scene, art, cancellationToken: TestContext.Current.CancellationToken);
        var empty = SceneCompositor.Render(scene, art, new SceneCompositorOptions
        {
            IncludeBackground = false,
            IncludedBodyOffsets = new HashSet<int>()
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(canonical.Image.Width > 1 && canonical.Image.Height > 1);
        Assert.Equal((canonical.Image.Width, canonical.Image.Height),
            (empty.Image.Width, empty.Image.Height));
        Assert.False(empty.HasBackground);
        Assert.Equal(0, empty.Drawn);
        Assert.Empty(empty.Placements);
        Assert.True(Array.TrueForAll(empty.Image.Rgba, value => value == 0));
    }

    private static int FirstIndex(IReadOnlyList<SceneBody> bodies, Func<SceneBody, bool> match)
    {
        for (var i = 0; i < bodies.Count; i++)
        {
            if (match(bodies[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsUnder(string art, string directory)
    {
        return art.StartsWith(directory, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasVisiblePixel(CanvasImage image)
    {
        for (var i = 3; i < image.Rgba.Length; i += 4)
        {
            if (image.Rgba[i] != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static (SceneDocument Scene, SceneArtLibrary Art) LoadScene(
        CorpusBuild build, string stem)
    {
        var file = build.SceneFiles.First(path =>
            Path.GetFileNameWithoutExtension(path).Equals(stem, StringComparison.OrdinalIgnoreCase));
        var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
        return (scene, SceneArtLibrary.ForScene(Entry(build, file, scene), build.InstalledDir));
    }

    private static SceneEntry Entry(CorpusBuild build, string file, SceneDocument scene)
    {
        return new SceneEntry
        {
            Path = file,
            Stem = Path.GetFileNameWithoutExtension(file),
            RelativePath = Path.GetRelativePath(build.InstalledDir, file),
            Generation = scene.Generation,
            ArtContainer = build.SceneArtFor(file)
        };
    }
}