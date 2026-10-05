// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks exact revision-pair admission, installation locality and retained source-read ownership.</summary>
public sealed class Gr2MaterialTextureProfileTests
{
    /// <summary>Both complete observed digests and lengths must match before the measured policy can be selected.</summary>
    /// <param name="changed">Zero matches; other values alter one independent part of the evidence pair.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void ExactPairIsRequiredAndSourceIdentitiesAreRetained(int changed)
    {
        var executable = Convert.FromHexString(Gr2MaterialTextureProfile.ExecutableRevision);
        var library = Convert.FromHexString(Gr2MaterialTextureProfile.LibraryRevision);
        if (changed == 1) executable[^1] ^= 1;
        if (changed == 2) library[^1] ^= 1;
        if (changed == 5) library = library[..^1];
        var profile = Gr2MaterialTextureProfile.Match("source/engine#occurrence=4",
            Gr2MaterialTextureProfile.ExecutableLength + (changed == 3 ? 1 : 0), executable,
            "source/library#occurrence=9", Gr2MaterialTextureProfile.LibraryLength + (changed == 4 ? -1 : 0), library,
            TestContext.Current.CancellationToken);
        if (changed != 0) { Assert.Null(profile); return; }
        Assert.NotNull(profile);
        Assert.Equal(Gr2MaterialTextureProfile.Profile, profile.PolicyId);
        var evidence = JsonNode.Parse(profile.SourceEvidenceJson)!;
        Assert.Equal("source/engine#occurrence=4", evidence["executable"]!["sourceIdentity"]!.GetValue<string>());
        Assert.Equal("source/library#occurrence=9", evidence["library"]!["sourceIdentity"]!.GetValue<string>());
        Assert.Equal(Gr2MaterialTextureProfile.ExecutableRevision, evidence["executable"]!["sha256"]!.GetValue<string>());
        Assert.Equal(Gr2MaterialTextureProfile.LibraryRevision, evidence["library"]!["sha256"]!.GetValue<string>());
    }

    /// <summary>Missing, duplicate, unrelated and nearer incomplete evidence never authorize an outer installation.</summary>
    /// <param name="scenario">Selects missing DLL, duplicate executable, unrelated installation or incomplete nested pair.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task InvalidLocalityDoesNotOpenEvidence(int scenario)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var model = source.Add("install/nested/Models/props", "barrel.gr2", [1]);
        var location = scenario == 2 ? "other-install" : "install";
        source.Add(location, "sb_lcp.exe", [2], Gr2MaterialTextureProfile.ExecutableLength);
        if (scenario != 0) source.Add(location, "granny2.dll", [3], Gr2MaterialTextureProfile.LibraryLength);
        if (scenario == 1) source.Add(location, "SB_LCP.EXE", [4], Gr2MaterialTextureProfile.ExecutableLength);
        if (scenario == 3) source.Add("install/nested", "granny2.dll", [5], Gr2MaterialTextureProfile.LibraryLength);
        await using var projected = new ArchiveModelAssetSource(AssetBrowserCatalog.FromArchive(source), token);
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream([1]);
        var context = new ModelReadContext(projected.GetItem(model.Reference), input, cache);
        Assert.Null(Gr2MaterialTextureProfile.Find(context, token));
        Assert.Empty(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>The exact consumed wrong-revision bytes change the existing forward-only archive fingerprint.</summary>
    [Fact]
    public async Task SourceReadsPreserveOccurrenceAndFingerprintWithoutReadingTheModel()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var model = source.Add("install/Models/props", "barrel.gr2", [1]);
        var bytes = new byte[Gr2MaterialTextureProfile.ExecutableLength];
        var executable = source.Add("install", "sb_lcp.exe", bytes);
        source.Add("install", "granny2.dll", [2], Gr2MaterialTextureProfile.LibraryLength);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        using var before = new SourceReadFingerprint(token);
        await using (var projected = new ArchiveModelAssetSource(catalog, token,
            (reference, stream) => before.ObserveReads(reference.ToString(), stream, catalog.GetEntry(reference).Length)))
        await using (var cache = new AseModelReadCache())
        using (var input = new MemoryStream([1]))
            Assert.Null(Gr2MaterialTextureProfile.Find(new ModelReadContext(projected.GetItem(model.Reference), input, cache), token));
        Assert.Equal(executable.Reference, Assert.Single(source.Opened));
        Assert.Equal(1, before.Count);
        Assert.Equal(0, source.ActiveStreams);
        var beforeHash = before.Complete();
        Assert.NotNull(beforeHash);
        bytes[^1] = 1;
        source.Opened.Clear();
        using var after = new SourceReadFingerprint(token);
        await using (var projected = new ArchiveModelAssetSource(catalog, token,
            (reference, stream) => after.ObserveReads(reference.ToString(), stream, catalog.GetEntry(reference).Length)))
        await using (var cache = new AseModelReadCache())
        using (var input = new MemoryStream([1]))
            Assert.Null(Gr2MaterialTextureProfile.Find(new ModelReadContext(projected.GetItem(model.Reference), input, cache), token));
        Assert.Equal(executable.Reference, Assert.Single(source.Opened));
        Assert.Equal(1, after.Count);
        Assert.NotEqual(beforeHash, after.Complete());
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Cancellation before discovery or after opening preserves the source owner and releases the evidence cursor.</summary>
    /// <param name="duringOpen">Whether the source retires immediately after returning its opened cursor.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationPropagatesAndRetiresOnlyOwnedStreams(bool duringOpen)
    {
        await using var source = new ArchiveModelTestSource();
        var model = source.Add("Models/props", "barrel.gr2", [1]);
        var executable = source.Add("", "sb_lcp.exe", new byte[Gr2MaterialTextureProfile.ExecutableLength]);
        source.Add("", "granny2.dll", [2], Gr2MaterialTextureProfile.LibraryLength);
        await using var projected = new ArchiveModelAssetSource(AssetBrowserCatalog.FromArchive(source), TestContext.Current.CancellationToken);
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream([1]);
        var context = new ModelReadContext(projected.GetItem(model.Reference), input, cache);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (duringOpen) source.OnOpened = _ => canceled.Cancel();
        else await canceled.CancelAsync();
        Assert.ThrowsAny<OperationCanceledException>(() => Gr2MaterialTextureProfile.Find(context, canceled.Token));
        if (duringOpen) Assert.Equal(executable.Reference, Assert.Single(source.Opened));
        else Assert.Empty(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Forward-only sources must supply the exact recorded extent and immediate EOF.</summary>
    /// <param name="extra">Whether the executable contains an extra byte instead of being truncated.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedForwardOnlyExtentCannotQualify(bool extra)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var model = source.Add("Models/props", "barrel.gr2", [1]);
        var executable = source.Add("", "sb_lcp.exe", new byte[extra ? Gr2MaterialTextureProfile.ExecutableLength + 1 : 1],
            Gr2MaterialTextureProfile.ExecutableLength);
        source.Add("", "granny2.dll", [2], Gr2MaterialTextureProfile.LibraryLength);
        await using var projected = new ArchiveModelAssetSource(AssetBrowserCatalog.FromArchive(source), token);
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream([1]);
        Assert.Null(Gr2MaterialTextureProfile.Find(new ModelReadContext(projected.GetItem(model.Reference), input, cache), token));
        Assert.Equal(executable.Reference, Assert.Single(source.Opened));
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>Catalog exhaustion is an explicit refusal, while an exactly full unsupported catalog remains generic.</summary>
    /// <param name="entries">The number of lightweight metadata entries yielded by the borrowed source.</param>
    [Theory]
    [InlineData(100_000)]
    [InlineData(100_001)]
    public async Task CatalogDiscoveryLimitIsExplicit(int entries)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new Gr2MaterialProfileBudgetSource(entries);
        var item = new ModelSourceItem(source, new AssetEntry(new AssetReference(source.Id, "Models/model.gr2"), 1));
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream([1]);
        var context = new ModelReadContext(item, input, cache);
        if (entries == 100_000) Assert.Null(Gr2MaterialTextureProfile.Find(context, token));
        else Assert.Contains("100,000 catalog entries", Assert.Throws<NotSupportedException>(() =>
            Gr2MaterialTextureProfile.Find(context, token)).Message, StringComparison.Ordinal);
        Assert.Equal(entries, source.Enumerated);
        Assert.Equal(0, source.Opened);
    }

    /// <summary>Ancestor overflow is refused before source enumeration instead of silently selecting generic material behavior.</summary>
    /// <param name="directories">Path depth; the empty source root is also an ancestor.</param>
    [Theory]
    [InlineData(255)]
    [InlineData(256)]
    public async Task AncestorDiscoveryLimitIsExplicit(int directories)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new Gr2MaterialProfileBudgetSource(1);
        var path = string.Join('/', Enumerable.Repeat("dir", directories)) + "/model.gr2";
        var item = new ModelSourceItem(source, new AssetEntry(new AssetReference(source.Id, path), 1));
        await using var cache = new AseModelReadCache();
        using var input = new MemoryStream([1]);
        var context = new ModelReadContext(item, input, cache);
        if (directories == 255) Assert.Null(Gr2MaterialTextureProfile.Find(context, token));
        else Assert.Contains("256 ancestor directories", Assert.Throws<NotSupportedException>(() =>
            Gr2MaterialTextureProfile.Find(context, token)).Message, StringComparison.Ordinal);
        Assert.Equal(directories == 255 ? 1 : 0, source.Enumerated);
        Assert.Equal(0, source.Opened);
    }

    /// <summary>Physical evidence uses the caller's existing same-read transcript and stops at an incomplete inner installation.</summary>
    [Fact]
    public void PhysicalEvidenceIsFingerprintedAndNearestInstallationIsAuthoritative()
    {
        using var temporary = new ModelExportTestDirectory();
        Directory.CreateDirectory(temporary.Root);
        var bytes = new byte[Gr2MaterialTextureProfile.ExecutableLength];
        var executable = Path.Combine(temporary.Root, "sb_lcp.exe");
        File.WriteAllBytes(executable, bytes);
        File.WriteAllBytes(Path.Combine(temporary.Root, "granny2.dll"), new byte[Gr2MaterialTextureProfile.LibraryLength]);
        var model = Path.Combine(temporary.Root, "nested", "Models", "props", "barrel.gr2");
        var token = TestContext.Current.CancellationToken;
        using var before = new SourceReadFingerprint(token);
        Assert.Null(Gr2MaterialTextureProfile.Find(model, before, token));
        Assert.Equal(1, before.Count);
        bytes[^1] = 1;
        File.WriteAllBytes(executable, bytes);
        using var after = new SourceReadFingerprint(token);
        Assert.Null(Gr2MaterialTextureProfile.Find(model, after, token));
        Assert.Equal(1, after.Count);
        Assert.NotEqual(before.Complete(), after.Complete());
        Directory.CreateDirectory(Path.Combine(temporary.Root, "nested"));
        File.WriteAllBytes(Path.Combine(temporary.Root, "nested", "granny2.dll"), [1]);
        using var nearer = new SourceReadFingerprint(token);
        Assert.Null(Gr2MaterialTextureProfile.Find(model, nearer, token));
        Assert.Equal(0, nearer.Count);
        Assert.False(File.Exists(model));
    }
}
