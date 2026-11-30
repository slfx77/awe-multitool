using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises image occurrence adaptation through Shared's real selection rules and source lifetime.</summary>
public sealed class CanvasCheckSelectionTests
{
    /// <summary>Source checks include later recovery; exclusions survive disappearance, renamed handles and live refresh.</summary>
    [Fact]
    public async Task RefreshedLiveAndRecoveredHandlesRetainExactChecks()
    {
        await using var session = await OpenSessionAsync();
        var live = Image("textures.omt", 10);
        var source = Container("textures.omt", live);
        var checks = new CanvasCheckSelection(session.Current!, [source]);
        checks.SetChecked(source, true);
        var refreshedLive = live with { Name = "refreshed live label" };
        var recovered = Image(source.Path, 100, CanvasOrigin.Recovered);
        checks.SetItems(source, [refreshedLive, recovered]);
        Assert.False(checks.Contains(source, live));
        Assert.True(checks.IsChecked(source, refreshedLive));
        Assert.True(checks.IsChecked(source, recovered));
        Assert.Throws<ArgumentException>(() => checks.SetChecked(source, live, false));

        checks.SetChecked(source, recovered, false);
        Assert.Null(checks.GetState(source));
        checks.SetItems(source, [refreshedLive]);
        Assert.False(checks.Contains(source, recovered));
        Assert.True(checks.GetState(source));
        var rediscovered = recovered with { Name = "another recovered label" };
        var nextLive = refreshedLive with { };
        var later = Image(source.Path, 200, CanvasOrigin.Recovered);
        checks.SetItems(source, [nextLive, rediscovered, later]);
        Assert.False(checks.Contains(source, refreshedLive));
        Assert.False(checks.IsChecked(source, rediscovered));
        Assert.True(checks.IsChecked(source, later));
        Assert.Equal(2, checks.SelectedCount);
        checks.SetChecked(source, true);
        Assert.True(checks.GetState(source));
        Assert.Equal(3, checks.SelectedCount);

        checks.Clear();
        checks.SetItems(source, []);
        checks.SetItems(source, [nextLive, rediscovered, later]);
        Assert.False(checks.GetState(source));
        Assert.Empty(checks.CaptureSelected());
    }

    /// <summary>A complete refresh removes old live extents instead of appending them to a newly opened container.</summary>
    [Fact]
    public async Task ReplacingDirectoryMetadataRetiresEveryOldExtentAndKeepsCapturedExports()
    {
        await using var session = await OpenSessionAsync();
        var old = Image("textures.omt", 10);
        var source = Container("textures.omt", old);
        var checks = new CanvasCheckSelection(session.Current!, [source]);
        checks.SetChecked(source, old, true);
        var capture = checks.CaptureSelected();
        var moved = old with { Offset = 20 };
        checks.SetItems(source, [moved]);
        Assert.False(checks.Contains(source, old));
        Assert.False(checks.IsChecked(source, moved));
        Assert.Equal(0, checks.SelectedCount);
        Assert.Same(old, Assert.Single(capture));

        var collection = Assert.IsAssignableFrom<ICollection<CanvasRef>>(capture);
        Assert.True(collection.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => collection.Clear());
        checks.SetChecked(source, true);
        Assert.Same(moved, Assert.Single(checks.CaptureSelected()));
        checks.SetItems(source, []);
        Assert.True(checks.GetState(source));
        Assert.Empty(checks.CaptureSelected());
    }

    /// <summary>Matching names never merge extents; container aliases and duplicate handles for one extent export once.</summary>
    [Fact]
    public async Task SourceExtentOriginAndChunkIdentifyImagesInsteadOfNames()
    {
        await using var session = await OpenSessionAsync(StringComparer.OrdinalIgnoreCase);
        var first = Image("one.omt", 10);
        var alias = first with { Name = "different name" };
        var offset = first with { Offset = 20 };
        var length = first with { Length = 24 };
        var chunk = first with { ChunkId = 9 };
        var source = Container("one.omt", first, first, alias, offset, length, chunk);
        var sourceAlias = Container("ONE.OMT", first with { SourcePath = "ONE.OMT" });
        var other = Image("two.omt", 10);
        var otherSource = Container("two.omt", other);
        var checks = new CanvasCheckSelection(session.Current!, [source, sourceAlias, otherSource]);
        checks.SetChecked(source, true);
        checks.SetChecked(sourceAlias, true);
        checks.SetChecked(otherSource, true);
        Assert.Equal(5, checks.SelectedCount);
        var capture = checks.CaptureSelected();
        Assert.Contains(first, capture);
        Assert.DoesNotContain(alias, capture);
        Assert.Contains(offset, capture);
        Assert.Contains(length, capture);
        Assert.Contains(chunk, capture);
        Assert.Contains(other, capture);

        checks.SetChecked(source, alias, false);
        Assert.False(checks.IsChecked(source, first));
        Assert.False(checks.IsChecked(sourceAlias, sourceAlias.Live[0]));
        Assert.Equal(4, checks.SelectedCount);
        var recovered = first with { Origin = CanvasOrigin.Recovered };
        checks.SetItems(source, [first, alias, offset, length, chunk, recovered]);
        Assert.True(checks.IsChecked(source, recovered));
        Assert.False(checks.IsChecked(source, first));
        Assert.Equal(5, checks.SelectedCount);
    }

    /// <summary>Loose files with equal stems in distinct folders remain distinct; case aliases obey source equality.</summary>
    /// <param name="ignoreCase">Whether case aliases describe the same source file.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LooseImagesKeepDirectoryIdentityAndUseTheSourceComparer(bool ignoreCase)
    {
        await using var session = await OpenSessionAsync(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var first = Image("level-a/texture.png", 0, CanvasOrigin.LooseFile);
        var alias = first with { SourcePath = "LEVEL-A/TEXTURE.PNG", Name = "case alias" };
        var other = Image("level-b/texture.png", 0, CanvasOrigin.LooseFile);
        var source = Loose(first, alias, other);
        var checks = new CanvasCheckSelection(session.Current!, [source]);
        checks.SetChecked(source, true);
        Assert.Equal(ignoreCase ? 2 : 3, checks.SelectedCount);
        checks.SetChecked(source, alias, false);
        Assert.Equal(!ignoreCase, checks.IsChecked(source, first));
        Assert.False(checks.IsChecked(source, alias));
        Assert.True(checks.IsChecked(source, other));
        Assert.Null(checks.GetState(source));
    }

    /// <summary>Foreign or record-equal handles cannot change membership, and a failed refresh retains old selection.</summary>
    [Fact]
    public async Task InvalidReplacementIsAtomicAndRecordEqualityDoesNotGrantMembership()
    {
        await using var session = await OpenSessionAsync();
        var live = Image("one.omt", 10);
        var source = Container("one.omt", live);
        var checks = new CanvasCheckSelection(session.Current!, [source]);
        checks.SetChecked(source, true);
        var capture = checks.CaptureSelected();
        Assert.False(checks.Contains(source with { }, live));
        Assert.False(checks.Contains(source, live with { }));
        Assert.Throws<ArgumentException>(() => checks.SetChecked(source with { }, true));
        Assert.Throws<ArgumentException>(() => checks.SetItems(source with { }, [live]));
        Assert.Throws<ArgumentException>(() => checks.SetChecked(source, live with { }, true));
        Assert.Throws<ArgumentException>(() => checks.SetItems(source,
            [live with { }, Image("foreign.omt", 30, CanvasOrigin.Recovered)]));
        Assert.Same(capture, checks.CaptureSelected());
        Assert.True(checks.Contains(source, live));
        Assert.Throws<ArgumentException>(() => checks.SetItems(source, [live with { Origin = CanvasOrigin.LooseFile }]));
        Assert.Throws<ArgumentException>(() => checks.SetItems(source, [live with { Origin = (CanvasOrigin)99 }]));
        Assert.Same(capture, checks.CaptureSelected());
    }

    /// <summary>Visible-row batches preserve hidden checks and reject any invalid tail before changing a single rule.</summary>
    [Fact]
    public async Task BatchedChecksDeduplicateVisibleHandlesAndRejectInvalidTailAtomically()
    {
        await using var session = await OpenSessionAsync();
        var first = Image("textures.omt", 10);
        var second = Image("textures.omt", 20);
        var hidden = Image("textures.omt", 30);
        var uncheckedHidden = Image("textures.omt", 40);
        var source = Container("textures.omt", first, second, hidden, uncheckedHidden);
        var checks = new CanvasCheckSelection(session.Current!, [source]);
        checks.SetChecked(source, hidden, true);
        checks.SetChecked([(source, first), (source, first), (source, second)], true);
        Assert.Equal(3, checks.SelectedCount);
        Assert.True(checks.IsChecked(source, hidden));
        Assert.False(checks.IsChecked(source, uncheckedHidden));
        var capture = checks.CaptureSelected();
        Assert.Throws<ArgumentException>(() => checks.SetChecked(
            [(source, first), (source, second), (source, uncheckedHidden with { })], false));
        Assert.Same(capture, checks.CaptureSelected());
        Assert.True(checks.IsChecked(source, first));
        Assert.True(checks.IsChecked(source, second));
        checks.SetChecked([(source, first), (source, second)], false);
        Assert.Same(hidden, Assert.Single(checks.CaptureSelected()));
    }

    /// <summary>Source replacement or closure rejects stale membership changes without mutating previously captured handles.</summary>
    /// <param name="replace">Whether a new source replaces the old one instead of closing its session.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetiredGenerationRejectsChangesAndCapture(bool replace)
    {
        await using var session = await OpenSessionAsync();
        var live = Image("textures.omt", 10);
        var source = Container("textures.omt", live);
        var snapshot = session.Current!;
        var checks = new CanvasCheckSelection(snapshot, [source]);
        checks.SetChecked(source, true);
        var capture = checks.CaptureSelected();
        if (replace) await session.ReplaceAsync(new FolderAssetSource(Path.GetTempPath()), TestContext.Current.CancellationToken);
        else await session.DisposeAsync();

        Assert.False(checks.Contains(source, live));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.SetItems(source, []));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.SetChecked(source, false));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.SetChecked(source, live, false));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.SetChecked([(source, live)], false));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.Clear());
        Assert.ThrowsAny<OperationCanceledException>(() => checks.CaptureSelected());
        Assert.ThrowsAny<OperationCanceledException>(() => new CanvasCheckSelection(snapshot, [source]));
        Assert.Same(live, Assert.Single(capture));
    }

    /// <summary>An empty container retains its check rule for newly discovered images and clears it explicitly.</summary>
    [Fact]
    public async Task EmptySourceChecksCoverFutureImages()
    {
        await using var session = await OpenSessionAsync();
        var source = Container("empty.omt");
        var checks = new CanvasCheckSelection(session.Current!, [source]);
        Assert.False(checks.GetState(source));
        checks.SetChecked(source, true);
        Assert.True(checks.GetState(source));
        Assert.Equal(0, checks.SelectedCount);
        var recovered = Image(source.Path, 10, CanvasOrigin.Recovered);
        checks.SetItems(source, [recovered]);
        Assert.True(checks.IsChecked(source, recovered));
        checks.Clear();
        Assert.False(checks.GetState(source));
        Assert.Empty(checks.CaptureSelected());
    }

    /// <summary>Scanned live catalogs reject duplicate groups, recovered entries and foreign source kinds or paths.</summary>
    [Fact]
    public async Task ConstructionRejectsInconsistentProvenance()
    {
        await using var session = await OpenSessionAsync();
        var live = Image("textures.omt", 10);
        var source = Container("textures.omt", live);
        var snapshot = session.Current!;
        Assert.Throws<ArgumentException>(() => new CanvasCheckSelection(snapshot, [source, source]));
        Assert.Throws<ArgumentException>(() => new CanvasCheckSelection(snapshot,
            [Container(source.Path, live with { Origin = CanvasOrigin.Recovered })]));
        Assert.Throws<ArgumentException>(() => new CanvasCheckSelection(snapshot,
            [Container(source.Path, live with { SourcePath = "another.omt" })]));
        Assert.Throws<ArgumentException>(() => new CanvasCheckSelection(snapshot, [Loose(live)]));
        Assert.Throws<ArgumentException>(() => new CanvasCheckSelection(snapshot,
            [Container(source.Path, live with { Origin = CanvasOrigin.LooseFile })]));
    }

    /// <summary>Creates a real source generation without opening image payloads or enumerating temporary files.</summary>
    /// <param name="comparer">An optional explicit source equality policy independent of the host platform.</param>
    /// <returns>The session whose source is retired by the test.</returns>
    private static async Task<BrowserSession> OpenSessionAsync(StringComparer? comparer = null)
    {
        var session = new BrowserSession();
        IAssetSource source = comparer is null ? new FolderAssetSource(Path.GetTempPath()) : new AudioSelectionTestSource(comparer);
        await session.ReplaceAsync(source, TestContext.Current.CancellationToken);
        return session;
    }

    /// <summary>Creates an exact metadata-only occurrence with a deliberately nonunique display name.</summary>
    /// <param name="path">The backing container or loose image identity.</param>
    /// <param name="offset">The source extent offset.</param>
    /// <param name="origin">The directory, recovery or loose-file provenance.</param>
    /// <returns>An immutable image handle requiring no fixture data.</returns>
    private static CanvasRef Image(string path, int offset, CanvasOrigin origin = CanvasOrigin.LiveChunk) => new()
    {
        SourcePath = path,
        Offset = offset,
        Length = 16,
        ChunkId = 2,
        Name = "same image",
        Origin = origin
    };

    /// <summary>Groups directory-listed handles under an exact container identity.</summary>
    /// <param name="path">The container pathname.</param>
    /// <param name="live">The original live handles.</param>
    /// <returns>A source catalog with an intentionally nonunique label.</returns>
    private static CanvasSource Container(string path, params CanvasRef[] live) => new()
    {
        Path = path,
        DisplayName = "same container",
        IsLooseFiles = false,
        Live = live
    };

    /// <summary>Groups loose files without flattening their full pathname identities.</summary>
    /// <param name="live">The original loose image handles.</param>
    /// <returns>The single loose-file catalog group.</returns>
    private static CanvasSource Loose(params CanvasRef[] live) => new()
    {
        Path = "",
        DisplayName = "Loose",
        IsLooseFiles = true,
        Live = live
    };
}
