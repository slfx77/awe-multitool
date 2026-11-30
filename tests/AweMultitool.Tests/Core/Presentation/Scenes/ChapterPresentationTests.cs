// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Presentation.Scenes;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Tests.Core.Presentation.Scenes;

/// <summary>Checks chapter navigation against authored paths and exact source identities without touching a filesystem.</summary>
public sealed class ChapterPresentationTests
{
    private const string Root = "C:/fixtures";

    /// <summary>Installation-relative authored paths ascend out of Scenes while duplicate installs and chapter rows retain distinct identities.</summary>
    [Fact]
    public void InstallRelativeReferencesPreserveOriginalOrderStartMarkersAndOccurrences()
    {
        var first = Chapter(Root + "/Movie/DATA1/Scenes/Chapter1a.loc",
            ("Scenes\\SBHouse\\SBSink.sb4", false), ("*scenes/sbhouse/sbsink.SB4", false), ("Scenes\\Missing.sb4", false));
        var second = Chapter(Root + "/LCP/DATA1/scenes/Chapter1a.loc", ("Scenes\\SBHouse\\SBSink.sb4", true));
        var movie = Scene(Root + "/Movie/DATA1/scenes/SBHouse/SBSink.sb4");
        var lcp = Scene(Root + "/LCP/DATA1/Scenes/SBHouse/SBSink.sb4");
        var chapters = new List<ChapterSource> { first, second };
        var scenes = new List<SceneEntry> { movie, lcp };
        var identity = new object();
        var presentation = new ChapterPresentation(chapters, scenes, "C:\\fixtures\\", identity, 6,
            TestContext.Current.CancellationToken);
        chapters.Clear();
        scenes.Clear();
        var file = presentation.File(first);
        Assert.Equal(6, presentation.Domain.TargetCount);
        Assert.Same(identity, presentation.Domain.SourceIdentity);
        Assert.Equal(6, presentation.Domain.SourceGeneration);
        Assert.Equal(first.Path, Value(file.Facts, "Source path"));
        Assert.Equal("3", Value(file.Facts, "Scene entries"));
        Assert.Equal("1", Value(file.Facts, "Start markers"));
        Assert.Equal("Chapter index", file.Caption!.Resolve(Strings()));
        Assert.Equal("Chapter1a.loc", file.Title.Resolve(Strings()));
        Assert.Equal(3, file.Links.Count);
        Assert.StartsWith("Entry 0: Scenes\\SBHouse\\SBSink.sb4", file.Links[0].Label.Resolve(Strings()), StringComparison.Ordinal);
        Assert.StartsWith("Entry 1 (start): scenes/sbhouse/sbsink.SB4", file.Links[1].Label.Resolve(Strings()), StringComparison.Ordinal);
        Assert.Contains("Missing scene", file.Links[2].Label.Resolve(Strings()), StringComparison.Ordinal);
        Assert.Null(file.Links[2].Target);
        Assert.True(presentation.TryResolveScene(file.Links[0].Target!, out var resolved));
        Assert.Same(movie, resolved);
        Assert.True(presentation.TryResolveScene(file.Links[1].Target!, out resolved));
        Assert.Same(movie, resolved);
        Assert.NotEqual(file.Links[0].Target, file.Links[1].Target);
        var other = Assert.Single(presentation.File(second).Links);
        Assert.True(presentation.TryResolveScene(other.Target!, out resolved));
        Assert.Same(lcp, resolved);
        Assert.NotEqual(file.Links[0].Target, other.Target);
        Assert.False(presentation.TryResolveScene(file.Target!, out resolved));
        Assert.Null(resolved);
        Assert.False(presentation.TryResolveScene(new InspectionTarget(presentation.Domain, 3), out resolved));
        Assert.Null(resolved);
        Assert.Empty(file.Sections);
        Assert.Null(file.Text);
    }

    /// <summary>The nearest matching ancestor wins, but duplicate candidates at that scope never fall through to a convenient outer match.</summary>
    [Fact]
    public void NearestAncestorWinsAndAmbiguityDoesNotChooseAnotherScope()
    {
        var chapter = Chapter(Root + "/install/chapters/main.loc", ("Scenes/room.sb4", false));
        var near = Scene(Root + "/install/chapters/Scenes/room.sb4");
        var outer = Scene(Root + "/install/Scenes/room.sb4");
        var presentation = Presentation([chapter], [outer, near]);
        var link = Assert.Single(presentation.File(chapter).Links);
        Assert.True(presentation.TryResolveScene(link.Target!, out var resolved));
        Assert.Same(near, resolved);
        var duplicate = Scene(Root + "/INSTALL/CHAPTERS/scenes/ROOM.SB4");
        var ambiguous = Presentation([chapter], [outer, near, duplicate]);
        var unresolved = Assert.Single(ambiguous.File(chapter).Links);
        Assert.Null(unresolved.Target);
        Assert.Contains("Ambiguous (2 matching scenes)", unresolved.Label.Resolve(Strings()), StringComparison.Ordinal);
        Assert.False(ambiguous.TryResolveScene(new InspectionTarget(ambiguous.Domain, 1), out resolved));
        Assert.Null(resolved);
    }

    /// <summary>Fallback requires the complete authored relative path at a component boundary and one original candidate.</summary>
    [Fact]
    public void FallbackUsesUniqueFullPathSuffixRatherThanMatchingBasenames()
    {
        var chapter = Chapter(Root + "/chapters/main.loc", ("Scenes/room.sb4", false), ("Other/room.sb4", false));
        var exactSuffix = Scene(Root + "/install-a/Scenes/room.sb4");
        var misleadingPrefix = Scene(Root + "/install-b/NotScenes/room.sb4");
        var outside = Scene(Root + "-outside/install/Other/room.sb4");
        var presentation = Presentation([chapter], [misleadingPrefix, exactSuffix, outside]);
        var links = presentation.File(chapter).Links;
        Assert.True(presentation.TryResolveScene(links[0].Target!, out var resolved));
        Assert.Same(exactSuffix, resolved);
        Assert.Null(links[1].Target);
        Assert.Contains("Missing scene", links[1].Label.Resolve(Strings()), StringComparison.Ordinal);
        var otherInstall = Scene(Root + "/install-b/scenes/room.sb4");
        var ambiguous = Presentation([chapter], [exactSuffix, otherInstall]);
        Assert.Null(ambiguous.File(chapter).Links[0].Target);
        Assert.Contains("Ambiguous (2 matching scenes)", ambiguous.File(chapter).Links[0].Label.Resolve(Strings()), StringComparison.Ordinal);
    }

    /// <summary>Authored roots, drive-relative references and traversal are displayed as invalid instead of becoming external navigation.</summary>
    /// <param name="path">An unsafe authored path.</param>
    [Theory]
    [InlineData("C:\\fixtures\\Scenes\\room.sb4")]
    [InlineData("C:Scenes\\room.sb4")]
    [InlineData("/Scenes/room.sb4")]
    [InlineData("\\\\server\\share\\room.sb4")]
    [InlineData("../Scenes/room.sb4")]
    [InlineData("Scenes\\..\\room.sb4")]
    [InlineData("Scenes/\troom.sb4")]
    [InlineData("")]
    public void UnsafePathsNeverProduceNavigationTargets(string path)
    {
        var chapter = Chapter(Root + "/main.loc", (path, true));
        var presentation = Presentation([chapter], [Scene(Root + "/Scenes/room.sb4")]);
        var link = Assert.Single(presentation.File(chapter).Links);
        Assert.Null(link.Target);
        Assert.Contains("Invalid relative path", link.Label.Resolve(Strings()), StringComparison.Ordinal);
        Assert.Contains(path, link.Label.Resolve(Strings()), StringComparison.Ordinal);
    }

    /// <summary>Separator normalization is platform-independent and root containment uses segment boundaries.</summary>
    [Fact]
    public void SlashStylesDotsAndOutsideChapterRootsRemainExplicit()
    {
        var chapter = Chapter("/fixture/install/scenes/main.loc", (".\\scenes//room.sb4", false));
        var original = Scene("\\fixture\\install\\Scenes\\room.sb4");
        var presentation = new ChapterPresentation([chapter], [original], "/fixture", new object(), 0,
            TestContext.Current.CancellationToken);
        Assert.True(presentation.TryResolveScene(Assert.Single(presentation.File(chapter).Links).Target!, out var resolved));
        Assert.Same(original, resolved);
        var outsideChapter = Chapter("/fixture-other/main.loc", ("scenes/room.sb4", false));
        var outside = new ChapterPresentation([outsideChapter], [original], "/fixture", new object(), 0,
            TestContext.Current.CancellationToken);
        var invalid = Assert.Single(outside.File(outsideChapter).Links);
        Assert.Null(invalid.Target);
        Assert.Contains("Chapter is outside the selected root", invalid.Label.Resolve(Strings()), StringComparison.Ordinal);
    }

    /// <summary>Stale and rebound mappings cannot authorize navigation, even with identical source fields and row ordinals.</summary>
    [Fact]
    public void ForeignChaptersAndStaleDomainsAreRejected()
    {
        var chapter = Chapter(Root + "/main.loc", ("Scenes/room.sb4", false));
        var scene = Scene(Root + "/Scenes/room.sb4");
        var identity = new object();
        var original = new ChapterPresentation([chapter], [scene], Root, identity, 8, TestContext.Current.CancellationToken);
        var staleTarget = Assert.Single(original.File(chapter).Links).Target!;
        var replacement = new ChapterPresentation([chapter], [scene], Root, identity, 9, TestContext.Current.CancellationToken);
        var rebound = new ChapterPresentation([chapter], [scene], Root, identity, 8, TestContext.Current.CancellationToken);
        Assert.False(replacement.TryResolveScene(staleTarget, out var resolved));
        Assert.Null(resolved);
        Assert.False(rebound.TryResolveScene(staleTarget, out resolved));
        Assert.Null(resolved);
        Assert.Throws<ArgumentException>(() => original.File(new ChapterSource(chapter.Path, chapter.Chapter)));
        Assert.Throws<ArgumentException>(() => Presentation([chapter, chapter], [scene]));
        Assert.Throws<OperationCanceledException>(() => new ChapterPresentation([chapter], [scene], Root, identity, 8,
            new CancellationToken(canceled: true)));
    }

    /// <summary>Source strings remain unmodified while link captions, state labels and start markers respond to language changes.</summary>
    [Fact]
    public void LocalizationPreservesPathsIndicesAndExactSceneIdentity()
    {
        var chapter = Chapter(Root + "/{raw}.loc", ("Scenes/{raw}.sb4", true));
        var scene = Scene(Root + "/Scenes/{raw}.sb4");
        var presentation = Presentation([chapter], [scene]);
        var detail = presentation.File(chapter);
        var link = Assert.Single(detail.Links);
        var english = Strings();
        var pseudo = Strings(pseudo: true);
        Assert.Equal(detail.Title.Resolve(english), detail.Title.Resolve(pseudo));
        Assert.NotEqual(detail.Caption!.Resolve(english), detail.Caption.Resolve(pseudo));
        Assert.NotEqual(link.Label.Resolve(english), link.Label.Resolve(pseudo));
        Assert.Contains("Scenes/{raw}.sb4", link.Label.Resolve(pseudo), StringComparison.Ordinal);
        Assert.Contains(scene.Path, link.Label.Resolve(pseudo), StringComparison.Ordinal);
        Assert.All(detail.Facts, row => Assert.Equal(row.Value.Resolve(english), row.Value.Resolve(pseudo)));
        Assert.True(presentation.TryResolveScene(link.Target!, out var resolved));
        Assert.Same(scene, resolved);
        Assert.Equal("Choose a resolved scene to open it. Missing, ambiguous or invalid references remain listed in their original order.",
            detail.Note!.Resolve(english));
    }

    /// <summary>Empty chapters retain their file occurrence without inventing start scenes or links.</summary>
    [Fact]
    public void EmptyChapterHasOnlyItsOriginalFileOccurrence()
    {
        var chapter = Chapter(Root + "/empty.loc");
        var presentation = Presentation([chapter], []);
        var detail = presentation.File(chapter);
        Assert.Equal(1, presentation.Domain.TargetCount);
        Assert.Empty(detail.Links);
        Assert.Equal("0", Value(detail.Facts, "Scene entries"));
        Assert.Equal("0", Value(detail.Facts, "Start markers"));
    }

    /// <summary>Creates a chapter from independent fixed-width binary records using the real parser.</summary>
    /// <param name="path">The original source occurrence path.</param>
    /// <param name="rows">Ordered authored paths and independent start flags.</param>
    /// <returns>A parsed chapter source without any filesystem input.</returns>
    private static ChapterSource Chapter(string path, params (string Path, bool Start)[] rows)
    {
        var bytes = new byte[2 + 258 * rows.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, checked((ushort)rows.Length));
        for (var index = 0; index < rows.Length; index++)
        {
            var record = bytes.AsSpan(2 + 258 * index, 258);
            BinaryPrimitives.WriteUInt16LittleEndian(record, rows[index].Start ? (ushort)1 : (ushort)0);
            Encoding.Latin1.GetBytes(rows[index].Path, record[2..]);
        }
        var name = path.Replace('\\', '/').Split('/')[^1];
        return new ChapterSource(path, ChapterIndex.Parse(bytes, name));
    }

    /// <summary>Creates an original scene entry whose full path, rather than its display name, supplies navigation evidence.</summary>
    /// <param name="path">The exact catalog path.</param>
    /// <returns>A generation-3 scene occurrence without loading scene bytes.</returns>
    private static SceneEntry Scene(string path) => new()
    {
        Path = path,
        Stem = "same",
        RelativePath = "untrusted-display-path",
        Generation = SceneGeneration.Generation3
    };

    /// <summary>Constructs a test mapping with the standard lexical root and runner cancellation.</summary>
    /// <param name="chapters">Original chapter occurrences.</param>
    /// <param name="scenes">Original scene occurrences.</param>
    /// <returns>The current presentation mapping.</returns>
    private static ChapterPresentation Presentation(IReadOnlyList<ChapterSource> chapters, IReadOnlyList<SceneEntry> scenes) =>
        new(chapters, scenes, Root, new object(), 0, TestContext.Current.CancellationToken);

    /// <summary>Finds a uniquely named fact under the actual English catalog.</summary>
    /// <param name="rows">The copied summary rows.</param>
    /// <param name="name">The independently expected caption.</param>
    /// <returns>The exact display value.</returns>
    private static string Value(IEnumerable<DocumentProperty> rows, string name) =>
        Assert.Single(rows, row => row.Name.Resolve(Strings()) == name).Value.Resolve(Strings());

    /// <summary>Loads distributed application strings rather than substituting expected keys in tests.</summary>
    /// <param name="pseudo">Whether display resources should be expanded.</param>
    /// <returns>The application catalog.</returns>
    private static IStringCatalog Strings(bool pseudo = false) =>
        AppStrings.Create(CultureInfo.GetCultureInfo("en-US"), pseudo);
}
