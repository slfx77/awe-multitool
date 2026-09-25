// SPDX-License-Identifier: 0BSD
using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Presentation.Scenes;

namespace AweMultitool.Tests.Core.Presentation.Scenes;

/// <summary>Checks actual shipped chapter navigation without assuming every authored reference has a scanned destination.</summary>
/// <param name="paths">The explicitly staged private source roots.</param>
public sealed class ChapterPresentationCorpusTests(TestPaths paths)
{
    /// <summary>Preserves original row order and start markers while every navigable row identifies its exact scanned scene path.</summary>
    /// <param name="game">The staged generation-3 game.</param>
    /// <param name="expectedChapters">The existing independently recorded chapter count.</param>
    /// <param name="expectedRows">The existing independently recorded total authored scene references.</param>
    [CorpusTheory]
    [InlineData(AweGame.Movie, 12, 199)]
    [InlineData(AweGame.LightsCameraPants, 26, 302)]
    public void ShippedChapterLinksPreservePathsOrderAndExplicitResolution(AweGame game, int expectedChapters, int expectedRows)
    {
        var build = paths.Build(game);
        Assert.SkipWhen(build is null, $"{game} is not staged.");
        var catalog = SceneBrowserCatalog.Scan(build!.InstalledDir, TestContext.Current.CancellationToken);
        Assert.Empty(catalog.ChapterFailures);
        Assert.Equal(expectedChapters, catalog.Chapters.Count);
        var presentation = new ChapterPresentation(catalog.Chapters, catalog.Scenes, build.InstalledDir, new object(), 0,
            TestContext.Current.CancellationToken);
        var strings = AppStrings.Create(CultureInfo.GetCultureInfo("en-US"));
        var rows = 0;
        var resolved = 0;
        var missing = 0;
        var ambiguous = 0;
        var invalid = 0;
        foreach (var chapter in catalog.Chapters)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            var document = presentation.File(chapter);
            Assert.Equal(chapter.Chapter.Scenes.Count, document.Links.Count);
            Assert.Equal(chapter.Path, document.Facts[0].Value.Resolve(strings));
            Assert.Equal(chapter.Chapter.Scenes.Count(static entry => entry.IsStart).ToString(CultureInfo.InvariantCulture),
                document.Facts[2].Value.Resolve(strings));
            for (var index = 0; index < chapter.Chapter.Scenes.Count; index++)
            {
                var authored = chapter.Chapter.Scenes[index];
                var link = document.Links[index];
                var label = link.Label.Resolve(strings);
                var prefix = "Entry " + index.ToString(CultureInfo.InvariantCulture) + (authored.IsStart ? " (start): " : ": ");
                Assert.StartsWith(prefix + authored.Path, label, StringComparison.Ordinal);
                rows++;
                if (link.Target is { } target)
                {
                    Assert.True(presentation.TryResolveScene(target, out var scene));
                    Assert.NotNull(scene);
                    Assert.Contains(catalog.Scenes, candidate => ReferenceEquals(candidate, scene));
                    var relative = Path.GetRelativePath(build.InstalledDir, scene.Path).Replace('\\', '/');
                    var original = authored.Path.Replace('\\', '/');
                    Assert.True(relative.Equals(original, StringComparison.OrdinalIgnoreCase) ||
                        relative.EndsWith("/" + original, StringComparison.OrdinalIgnoreCase),
                        $"Resolved chapter row '{authored.Path}' to unrelated catalog path '{relative}'.");
                    Assert.Contains("Resolved: " + scene.Path, label, StringComparison.Ordinal);
                    resolved++;
                    continue;
                }
                if (label.Contains("Missing scene", StringComparison.Ordinal)) missing++;
                else if (label.Contains("Ambiguous (", StringComparison.Ordinal)) ambiguous++;
                else
                {
                    Assert.True(label.Contains("Invalid relative path", StringComparison.Ordinal) ||
                        label.Contains("Chapter is outside the selected root", StringComparison.Ordinal), label);
                    invalid++;
                }
            }
        }
        Assert.Equal(expectedRows, rows);
        Assert.Equal(rows, resolved + missing + ambiguous + invalid);
        Assert.True(resolved > 0, "No shipped reference produced a verified scene navigation target.");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{game}: chapters={catalog.Chapters.Count}, authoredRows={rows}, resolved={resolved}, missing={missing}, ambiguous={ambiguous}, invalid={invalid}.");
    }
}
