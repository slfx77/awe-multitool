// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks native scene/chapter discovery against actual small files and the existing chapter corpus counts.</summary>
/// <param name="paths">The existing optional private-corpus locations.</param>
public sealed class SceneBrowserCatalogTests(TestPaths paths)
{
    /// <summary>Scene metadata stays unchanged while duplicate chapter basenames retain their independent paths and authored entries.</summary>
    [Fact]
    public void ScanRetainsSceneOrderAndDistinctChapterOccurrences()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var firstScene = Write(directory.Root, Path.Combine("a", "same.sb4"), [1]);
        var lastScene = Write(directory.Root, Path.Combine("z", "same.sb5"), [2]);
        var firstChapter = Write(directory.Root, Path.Combine("a", "same.loc"),
            ChapterBytes(("Scenes\\café-\u0080.sb4", true), ("*Scenes\\same.sb4", false), ("missing\\same.sb4", false)));
        var emptyChapter = Write(directory.Root, "empty.loc", ChapterBytes());
        var lastChapter = Write(directory.Root, Path.Combine("z", "same.LOC"), ChapterBytes(("scenes/last.sb5", false)));
        Write(directory.Root, "ignored.bin", ChapterBytes(("scenes/not-a-chapter.sb5", false)));
        Write(directory.Root, "ignored.loc.backup", ChapterBytes());
        var originalScenes = SceneCatalog.Scan(directory.Root, token);

        var result = SceneBrowserCatalog.Scan(directory.Root, token);

        Assert.Equal([firstScene, lastScene], result.Scenes.Select(scene => scene.Path));
        Assert.Equal(originalScenes.Select(scene => (scene.Path, scene.Stem, scene.RelativePath, scene.Generation, scene.ArtContainer)),
            result.Scenes.Select(scene => (scene.Path, scene.Stem, scene.RelativePath, scene.Generation, scene.ArtContainer)));
        Assert.Equal([firstChapter, emptyChapter, lastChapter], result.Chapters.Select(chapter => chapter.Path));
        Assert.Equal(["same.loc", "empty.loc", "same.LOC"], result.Chapters.Select(chapter => chapter.Chapter.Name));
        Assert.Equal(["Scenes\\café-€.sb4", "Scenes\\same.sb4", "missing\\same.sb4"],
            result.Chapters[0].Chapter.Scenes.Select(scene => scene.Path));
        Assert.Equal([true, true, false], result.Chapters[0].Chapter.Scenes.Select(scene => scene.IsStart));
        Assert.Empty(result.Chapters[1].Chapter.Scenes);
        Assert.Empty(result.ChapterFailures);
        foreach (var chapter in result.Chapters)
        {
            using var exclusive = File.Open(chapter.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(exclusive.Length >= 2);
        }
    }

    /// <summary>Malformed and unreadable chapters keep their paths and diagnostics without discarding valid scenes or chapters.</summary>
    [Fact]
    public void ChapterFailuresDoNotDiscardValidCatalogEntries()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var scene = Write(directory.Root, "room.sb5", [1, 2, 3]);
        var malformed = Write(directory.Root, "bad.loc", [1, 0]);
        var lockedPath = Write(directory.Root, "locked.loc", ChapterBytes());
        var valid = Write(directory.Root, "valid.loc", ChapterBytes(("scenes\\room.sb5", true)));
        SceneBrowserCatalogResult result;
        using (var locked = File.Open(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            result = SceneBrowserCatalog.Scan(directory.Root, token);

        Assert.Equal(scene, Assert.Single(result.Scenes).Path);
        Assert.Equal(valid, Assert.Single(result.Chapters).Path);
        Assert.Equal([malformed, lockedPath], result.ChapterFailures.Select(failure => failure.Path));
        Assert.All(result.ChapterFailures, failure => Assert.False(string.IsNullOrWhiteSpace(failure.Message)));
        Assert.Contains("bad.loc", result.ChapterFailures[0].Message, StringComparison.Ordinal);
        foreach (var path in new[] { scene, malformed, lockedPath, valid })
        {
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
    }

    /// <summary>Cancellation takes precedence over missing roots while legacy one-argument chapter discovery keeps its call shape and ordering.</summary>
    [Fact]
    public void CanceledAndMissingRootsRetainExistingDiscoverySemantics()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        cancellation.Cancel();
        var scanCanceled = Assert.Throws<OperationCanceledException>(() => SceneBrowserCatalog.Scan(directory.Root, cancellation.Token));
        var chaptersCanceled = Assert.Throws<OperationCanceledException>(() => SceneCatalog.ScanChapters(directory.Root, cancellation.Token));
        Assert.Equal(cancellation.Token, scanCanceled.CancellationToken);
        Assert.Equal(cancellation.Token, chaptersCanceled.CancellationToken);
        var missing = SceneBrowserCatalog.Scan(directory.Root, token);
        Assert.Empty(missing.Scenes);
        Assert.Empty(missing.Chapters);
        Assert.Empty(missing.ChapterFailures);
        Assert.False(Directory.Exists(directory.Root));
        var last = Write(directory.Root, Path.Combine("z", "same.loc"), ChapterBytes());
        var first = Write(directory.Root, Path.Combine("a", "same.LOC"), ChapterBytes());
        Func<string, IReadOnlyList<string>> originalCall = SceneCatalog.ScanChapters;

        Assert.Equal([first, last], originalCall(directory.Root));
        Assert.Equal(originalCall(directory.Root), SceneCatalog.ScanChapters(directory.Root, token));
        Assert.Throws<OperationCanceledException>(() => SceneBrowserCatalog.Scan(directory.Root, cancellation.Token));
        Assert.Throws<ArgumentNullException>(() => SceneCatalog.ScanChapters(null!, token));
        Assert.Throws<ArgumentNullException>(() => SceneBrowserCatalog.Scan(null!, token));
    }

    /// <summary>Mixed browser rows retain original objects and searchable authored paths without opening or resolving referenced scenes.</summary>
    [Fact]
    public void BrowserRowsPreserveSceneFieldsAndAuthoredChapterReferences()
    {
        using var directory = new ModelExportTestDirectory();
        var scene = new SceneEntry
        {
            Path = Path.Combine(directory.Root, "scenes", "room.sb4"),
            Stem = "room",
            RelativePath = Path.Combine("scenes", "room.sb4"),
            Generation = SceneGeneration.Generation3,
            ArtContainer = "original-art-path"
        };
        var sceneItem = new SceneBrowserItem(scene);
        Assert.Same(scene, sceneItem.Scene);
        Assert.Null(sceneItem.Chapter);
        Assert.Equal(scene.Path, sceneItem.Path);
        Assert.Equal(scene.Stem, sceneItem.Stem);
        Assert.Equal(scene.RelativePath, sceneItem.RelativePath);
        Assert.Equal(scene.ArtContainer, sceneItem.ArtContainer);
        Assert.Equal(SceneBrowserFilter.SearchFields(scene), SceneBrowserItem.SearchFields(sceneItem));

        ChapterSource source;
        using (var input = new MemoryStream(ChapterBytes(("Scenes\\room.sb4", false), ("missing/Scene.sb4", true)), writable: false))
            source = new ChapterSource(Path.Combine(directory.Root, "scenes", "chapter.loc"),
                ChapterIndex.Parse(input, "chapter.loc", TestContext.Current.CancellationToken));
        var chapterItem = new SceneBrowserItem(source, directory.Root);

        Assert.Null(chapterItem.Scene);
        Assert.Same(source, chapterItem.Chapter);
        Assert.Equal(source.Path, chapterItem.Path);
        Assert.Equal("chapter", chapterItem.Stem);
        Assert.Equal(Path.Combine("scenes", "chapter.loc"), chapterItem.RelativePath);
        Assert.Null(chapterItem.ArtContainer);
        Assert.Equal(["chapter", source.Path, chapterItem.RelativePath, "chapter.loc", "Scenes\\room.sb4", "missing/Scene.sb4"],
            SceneBrowserItem.SearchFields(chapterItem));
        Assert.False(Directory.Exists(directory.Root));
        Assert.Throws<ArgumentNullException>(() => new ChapterSource(null!, source.Chapter));
        Assert.Throws<ArgumentNullException>(() => new ChapterSource(source.Path, null!));
        Assert.Throws<ArgumentNullException>(() => new SceneBrowserItem((SceneEntry)null!));
        Assert.Throws<ArgumentNullException>(() => new SceneBrowserItem(source, null!));
    }

    /// <summary>The integrated browser retains the existing chapter and referenced-scene census without composing any room art.</summary>
    /// <param name="game">The already staged generation-three build.</param>
    /// <param name="chapterCount">Its independently recorded chapter count.</param>
    /// <param name="sceneReferences">Its independently recorded total authored chapter entries.</param>
    [CorpusTheory]
    [InlineData(AweGame.Movie, 12, 199)]
    [InlineData(AweGame.LightsCameraPants, 26, 302)]
    public void ShippedChaptersRetainExistingCensus(AweGame game, int chapterCount, int sceneReferences)
    {
        var build = paths.Build(game);
        Assert.SkipWhen(build is null, $"{game} is not staged.");

        var result = SceneBrowserCatalog.Scan(build!.InstalledDir, TestContext.Current.CancellationToken);

        Assert.Empty(result.ChapterFailures);
        Assert.Equal(chapterCount, result.Chapters.Count);
        Assert.Equal(sceneReferences, result.Chapters.Sum(source => source.Chapter.Scenes.Count));
        Assert.NotEmpty(result.Scenes);
    }

    /// <summary>Writes independently encoded little-endian chapter metadata, preserving supplied path bytes and start flags.</summary>
    /// <param name="entries">Original path text and flag values in authored order; 0x80 denotes the Windows-1252 euro sign.</param>
    /// <returns>The exact count-plus-fixed-slot payload accepted by the existing chapter format.</returns>
    private static byte[] ChapterBytes(params (string Path, bool Start)[] entries)
    {
        var bytes = new byte[2 + 258 * entries.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, checked((ushort)entries.Length));
        for (var index = 0; index < entries.Length; index++)
        {
            var offset = 2 + index * 258;
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), entries[index].Start ? (ushort)1 : (ushort)0);
            Encoding.Latin1.GetBytes(entries[index].Path, bytes.AsSpan(offset + 2, 256));
        }
        return bytes;
    }

    /// <summary>Writes one small original occurrence under the test's independently owned directory.</summary>
    /// <param name="root">The isolated fixture root.</param>
    /// <param name="relative">The exact relative source path and extension spelling.</param>
    /// <param name="bytes">The independently authored payload.</param>
    /// <returns>The complete path retained by the production catalog.</returns>
    private static string Write(string root, string relative, byte[] bytes)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
