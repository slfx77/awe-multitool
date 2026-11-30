using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks production audio occurrence adaptation through Shared's real recursive selection rules.</summary>
public sealed class AudioCheckSelectionTests
{
    /// <summary>Bank inclusion covers late recovery while an exact exclusion survives replacement discovery handles.</summary>
    [Fact]
    public async Task BankRulesIncludeLateRecoveryAndRetainExactExclusions()
    {
        await using var session = await OpenSessionAsync();
        var live = Sound("speech.omt", 10);
        var bank = Bank("speech.omt", live);
        var checks = new AudioCheckSelection(session.Current!, [bank]);
        Assert.False(checks.GetState(bank));
        checks.SetChecked(bank, true);
        var recovered = Sound(bank.Path, 90, AudioOrigin.Recovered);
        checks.SetRecovered(bank, [recovered]);
        Assert.True(checks.IsChecked(bank, recovered));
        Assert.Equal(2, checks.SelectedCount);

        checks.SetChecked(bank, recovered, false);
        Assert.Null(checks.GetState(bank));
        checks.SetRecovered(bank, []);
        Assert.False(checks.Contains(bank, recovered));
        Assert.True(checks.GetState(bank));
        Assert.Same(live, Assert.Single(checks.CaptureSelected()));
        var rediscovered = recovered with { Name = "new display label" };
        var later = Sound(bank.Path, 120, AudioOrigin.Recovered);
        checks.SetRecovered(bank, [rediscovered, later]);
        Assert.False(checks.IsChecked(bank, rediscovered));
        Assert.True(checks.IsChecked(bank, later));
        Assert.Null(checks.GetState(bank));
        Assert.Equal(2, checks.SelectedCount);

        checks.SetChecked(bank, true);
        Assert.True(checks.IsChecked(bank, rediscovered));
        Assert.True(checks.GetState(bank));
        Assert.Equal(3, checks.SelectedCount);
        checks.Clear();
        checks.SetRecovered(bank, []);
        checks.SetRecovered(bank, [rediscovered, later]);
        Assert.False(checks.GetState(bank));
        Assert.Empty(checks.CaptureSelected());
    }

    /// <summary>Names never merge extents; duplicate handles for the same complete occurrence export only once.</summary>
    [Fact]
    public async Task CompleteOccurrenceIdentityDeduplicatesAliasesWithoutMergingNamesOrExtents()
    {
        await using var session = await OpenSessionAsync(StringComparer.OrdinalIgnoreCase);
        var first = Sound("same.omt", 10);
        var alias = first with { Name = "renamed" };
        var nextExtent = first with { Offset = 20 };
        var differentLength = first with { Length = 24 };
        var differentChunk = first with { ChunkId = 3 };
        var bank = Bank("same.omt", first, alias, nextExtent, differentLength, differentChunk);
        var bankAlias = Bank("SAME.OMT", first with { SourcePath = "SAME.OMT" });
        var other = Sound("other.omt", 10);
        var otherBank = Bank("other.omt", other);
        var checks = new AudioCheckSelection(session.Current!, [bank, bankAlias, otherBank]);
        checks.SetChecked(bank, true);
        checks.SetChecked(bankAlias, true);
        checks.SetChecked(otherBank, true);
        Assert.Equal(5, checks.SelectedCount);
        var capture = checks.CaptureSelected();
        Assert.Contains(first, capture);
        Assert.DoesNotContain(alias, capture);
        Assert.Contains(nextExtent, capture);
        Assert.Contains(differentLength, capture);
        Assert.Contains(differentChunk, capture);
        Assert.Contains(other, capture);

        checks.SetChecked(bank, alias, false);
        Assert.False(checks.IsChecked(bank, first));
        Assert.False(checks.IsChecked(bankAlias, bankAlias.Live[0]));
        Assert.Equal(4, checks.SelectedCount);
        var recovered = first with { Origin = AudioOrigin.Recovered };
        checks.SetRecovered(bank, [recovered]);
        Assert.True(checks.IsChecked(bank, recovered));
        Assert.Equal(5, checks.SelectedCount);
    }

    /// <summary>Loose-file occurrence tokens follow the source comparer while retaining each first original spelling.</summary>
    /// <param name="ignoreCase">Whether differently cased source paths identify the same file.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LooseAliasesFollowSourcePathComparison(bool ignoreCase)
    {
        await using var session = await OpenSessionAsync(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var first = Sound("scene-a/voice.wav", 0, AudioOrigin.LooseFile);
        var alias = first with { SourcePath = "SCENE-A/VOICE.WAV", Name = "alias" };
        var bank = new AudioSource { Path = "", DisplayName = "Loose", IsLooseFiles = true, Live = [first, alias] };
        var checks = new AudioCheckSelection(session.Current!, [bank]);
        checks.SetChecked(bank, true);
        Assert.Equal(ignoreCase ? 1 : 2, checks.SelectedCount);
        checks.SetChecked(bank, alias, false);
        Assert.Equal(!ignoreCase, checks.IsChecked(bank, first));
        Assert.False(checks.IsChecked(bank, alias));
    }

    /// <summary>Retired recovery handles and foreign record-equal banks cannot mutate current membership.</summary>
    [Fact]
    public async Task RegistrationRejectsForeignAndRetiredHandlesAndFailedDiscoveryIsAtomic()
    {
        await using var session = await OpenSessionAsync();
        var live = Sound("voices.omt", 10);
        var bank = Bank("voices.omt", live);
        var checks = new AudioCheckSelection(session.Current!, [bank]);
        var recovered = Sound(bank.Path, 100, AudioOrigin.Recovered);
        checks.SetRecovered(bank, [recovered]);
        checks.SetChecked(bank, recovered, true);
        Assert.False(checks.Contains(bank with { }, live));
        Assert.False(checks.Contains(bank, live with { }));
        Assert.Throws<ArgumentException>(() => checks.SetChecked(bank with { }, true));
        Assert.Throws<ArgumentException>(() => checks.SetChecked(bank, live with { }, true));
        Assert.Throws<ArgumentException>(() => checks.SetRecovered(bank,
            [Sound("foreign.omt", 200, AudioOrigin.Recovered)]));
        Assert.True(checks.Contains(bank, recovered));
        Assert.Same(recovered, Assert.Single(checks.CaptureSelected()));

        var replacement = recovered with { };
        checks.SetRecovered(bank, [replacement]);
        Assert.False(checks.Contains(bank, recovered));
        Assert.Throws<ArgumentException>(() => checks.IsChecked(bank, recovered));
        Assert.Throws<ArgumentException>(() => checks.SetChecked(bank, recovered, false));
        Assert.True(checks.IsChecked(bank, replacement));
        Assert.Same(replacement, Assert.Single(checks.CaptureSelected()));
    }

    /// <summary>Captured exports remain immutable while subsequent checks and recovery catalogs change.</summary>
    [Fact]
    public async Task CapturedSelectionIsIndependentOfLaterChecksAndDiscovery()
    {
        await using var session = await OpenSessionAsync();
        var live = Sound("effects.omt", 10);
        var bank = Bank("effects.omt", live);
        var recovered = Sound(bank.Path, 100, AudioOrigin.Recovered);
        var checks = new AudioCheckSelection(session.Current!, [bank]);
        checks.SetRecovered(bank, [recovered]);
        checks.SetChecked(bank, true);
        var capture = checks.CaptureSelected();
        Assert.Equal(2, capture.Count);
        var collection = Assert.IsAssignableFrom<ICollection<AudioRef>>(capture);
        Assert.True(collection.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => collection.Clear());

        checks.SetRecovered(bank, []);
        checks.Clear();
        Assert.Empty(checks.CaptureSelected());
        Assert.Equal(2, capture.Count);
        Assert.Contains(recovered, capture);
        Assert.Contains(live, capture);
    }

    /// <summary>One visibility batch leaves hidden checks alone, deduplicates handles, and rejects a foreign tail atomically.</summary>
    [Fact]
    public async Task BatchedLeafChecksPreserveOtherRowsAndValidateBeforeChangingAnyRule()
    {
        await using var session = await OpenSessionAsync();
        var first = Sound("effects.omt", 10);
        var second = Sound("effects.omt", 20);
        var hidden = Sound("effects.omt", 30);
        var uncheckedHidden = Sound("effects.omt", 40);
        var bank = Bank("effects.omt", first, second, hidden, uncheckedHidden);
        var checks = new AudioCheckSelection(session.Current!, [bank]);
        checks.SetChecked(bank, hidden, true);

        checks.SetChecked([(bank, first), (bank, first), (bank, second)], true);
        Assert.Equal(3, checks.SelectedCount);
        Assert.True(checks.IsChecked(bank, hidden));
        Assert.False(checks.IsChecked(bank, uncheckedHidden));
        var beforeRejectedBatch = checks.CaptureSelected();
        Assert.Throws<ArgumentException>(() => checks.SetChecked(
            [(bank, first), (bank, second), (bank, uncheckedHidden with { })], false));
        Assert.Same(beforeRejectedBatch, checks.CaptureSelected());
        Assert.True(checks.IsChecked(bank, first));
        Assert.True(checks.IsChecked(bank, second));

        checks.SetChecked([(bank, first), (bank, second)], false);
        Assert.Same(hidden, Assert.Single(checks.CaptureSelected()));
    }

    /// <summary>Replacing or closing a source rejects new changes and captures without invalidating captured values.</summary>
    /// <param name="replace">Whether source retirement is caused by replacement rather than window closure.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetiredGenerationRejectsMutationsAndCapture(bool replace)
    {
        await using var session = await OpenSessionAsync();
        var live = Sound("speech.omt", 10);
        var bank = Bank("speech.omt", live);
        var snapshot = session.Current!;
        var checks = new AudioCheckSelection(snapshot, [bank]);
        checks.SetChecked(bank, true);
        var capture = checks.CaptureSelected();
        if (replace) await session.ReplaceAsync(new FolderAssetSource(Path.GetTempPath()), TestContext.Current.CancellationToken);
        else await session.DisposeAsync();

        Assert.True(snapshot.CancellationToken.IsCancellationRequested);
        Assert.False(checks.Contains(bank, live));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.SetChecked(bank, false));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.SetChecked(bank, live, false));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.SetRecovered(bank, []));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.Clear());
        Assert.ThrowsAny<OperationCanceledException>(() => checks.CaptureSelected());
        Assert.ThrowsAny<OperationCanceledException>(() => new AudioCheckSelection(snapshot, [bank]));
        Assert.Same(live, Assert.Single(capture));
    }

    /// <summary>Empty banks retain their recursive intent and separate loose files retain original path identity.</summary>
    [Fact]
    public async Task EmptyBankIntentAndLooseFilePathsRemainIndependent()
    {
        await using var session = await OpenSessionAsync();
        var empty = Bank("empty.omt");
        var first = Sound("scene-a/voice.wav", 0, AudioOrigin.LooseFile);
        var second = Sound("scene-b/voice.wav", 0, AudioOrigin.LooseFile);
        var loose = new AudioSource { Path = "", DisplayName = "Loose", IsLooseFiles = true, Live = [first, second] };
        var checks = new AudioCheckSelection(session.Current!, [empty, loose]);
        checks.SetChecked(empty, true);
        Assert.True(checks.GetState(empty));
        Assert.Equal(0, checks.SelectedCount);
        var recovered = Sound(empty.Path, 10, AudioOrigin.Recovered);
        checks.SetRecovered(empty, [recovered]);
        Assert.True(checks.IsChecked(empty, recovered));
        checks.SetChecked(loose, first, true);
        Assert.False(checks.IsChecked(loose, second));
        Assert.Null(checks.GetState(loose));
        Assert.Equal(2, checks.SelectedCount);
        checks.Clear();
        Assert.False(checks.GetState(empty));
        Assert.False(checks.GetState(loose));
    }

    /// <summary>Construction rejects repeated bank handles and inconsistent origin or backing-file metadata.</summary>
    [Fact]
    public async Task ConstructorRejectsRepeatedHandlesAndForeignLiveOccurrences()
    {
        await using var session = await OpenSessionAsync();
        var bank = Bank("bank.omt", Sound("bank.omt", 10));
        Assert.Throws<ArgumentException>(() => new AudioCheckSelection(session.Current!, [bank, bank]));
        Assert.Throws<ArgumentException>(() => new AudioCheckSelection(session.Current!,
            [Bank("bank.omt", Sound("other.omt", 10))]));
        Assert.Throws<ArgumentException>(() => new AudioCheckSelection(session.Current!,
            [Bank("bank.omt", Sound("bank.omt", 10, AudioOrigin.Recovered))]));
    }

    /// <summary>Creates a real Shared source generation without creating files or enumerating the temporary directory.</summary>
    /// <param name="comparer">An optional explicit source comparer independent of the test host's operating system.</param>
    /// <returns>The session whose source is disposed by the test.</returns>
    private static async Task<BrowserSession> OpenSessionAsync(StringComparer? comparer = null)
    {
        var session = new BrowserSession();
        IAssetSource source = comparer is null ? new FolderAssetSource(Path.GetTempPath()) : new AudioSelectionTestSource(comparer);
        await session.ReplaceAsync(source, TestContext.Current.CancellationToken);
        return session;
    }

    /// <summary>Creates one metadata-only source occurrence with intentionally repeated display names.</summary>
    /// <param name="path">The original backing-file identity.</param>
    /// <param name="offset">The original payload offset.</param>
    /// <param name="origin">The source kind; origin remains part of exact identity.</param>
    /// <returns>An immutable occurrence requiring no fixture payload.</returns>
    private static AudioRef Sound(string path, int offset, AudioOrigin origin = AudioOrigin.LiveChunk) => new()
    {
        SourcePath = path,
        Offset = offset,
        Length = 16,
        ChunkId = 2,
        Name = "same name",
        Origin = origin
    };

    /// <summary>Creates one container catalog around exact retained leaf handles.</summary>
    /// <param name="path">The original container identity.</param>
    /// <param name="live">Its directory-listed occurrences.</param>
    /// <returns>An immutable catalog whose list is copied by the selection adapter.</returns>
    private static AudioSource Bank(string path, params AudioRef[] live) => new()
    {
        Path = path,
        DisplayName = "same bank name",
        IsLooseFiles = false,
        Live = live
    };
}
