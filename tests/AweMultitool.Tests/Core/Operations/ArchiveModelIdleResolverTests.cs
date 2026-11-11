// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks that Files idle discovery uses exact retained installation evidence without opening guessed models or clips.</summary>
public sealed class ArchiveModelIdleResolverTests(TestPaths paths)
{
    private static readonly JsonSerializerOptions FixtureJson = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
    private const string ModelDirectory = "Models/biologist";
    private const string ModelName = "biologist_model.GR2";
    private const string SceneDirectory = "scenes/L3D_jellyfields";
    private const string SceneName = "JF_prof.sb5";
    private const string BfbbModelDirectory = "Models/People/sb";
    private const string BfbbModelName = "SB_Model.GR2";

    /// <summary>Missing or ambiguous executable evidence cannot authorize an idle or cause speculative payload reads.</summary>
    /// <param name="duplicate">Whether two original records declare the required executable path.</param>
    /// <param name="bfbb">Whether evidence uses BFBB's distinct engine profile.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task MissingOrDuplicateEvidenceDoesNotOpenPayloads(bool duplicate, bool bfbb)
    {
        await using var source = new ArchiveModelTestSource();
        var model = source.Add(bfbb ? BfbbModelDirectory : ModelDirectory, bfbb ? BfbbModelName : ModelName, [1]);
        source.Add(SceneDirectory, SceneName, [2]);
        source.Add(ModelDirectory, "biologist_idle1.GR2", [3]);
        if (duplicate)
        {
            var executable = bfbb ? "sb3.exe" : "sb_lcp.exe";
            var length = bfbb ? Gr2ModelIdleBinding.BfbbExecutableLength : Gr2ModelIdleBinding.ExecutableLength;
            source.Add("", executable, [4], length);
            source.Add("", executable.ToUpperInvariant(), [5], length);
        }
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), model.Reference);
        Assert.Null(await ArchiveModelIdleResolver.ResolveAsync(request, null, TestContext.Current.CancellationToken));
        Assert.Empty(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Wrong-size evidence is rejected from the catalog before allocating or reading it.</summary>
    /// <param name="difference">The discrepancy from the verified executable length.</param>
    /// <param name="bfbb">Whether evidence uses BFBB's distinct engine profile.</param>
    [Theory]
    [InlineData(-1, false)]
    [InlineData(1, false)]
    [InlineData(-1, true)]
    [InlineData(1, true)]
    public async Task WrongSizedEvidenceDoesNotReadModelOrScene(int difference, bool bfbb)
    {
        await using var source = new ArchiveModelTestSource();
        var model = source.Add(bfbb ? BfbbModelDirectory : ModelDirectory, bfbb ? BfbbModelName : ModelName, [1]);
        source.Add("", bfbb ? "sb3.exe" : "sb_lcp.exe", [2],
            (bfbb ? Gr2ModelIdleBinding.BfbbExecutableLength : Gr2ModelIdleBinding.ExecutableLength) + difference);
        source.Add(SceneDirectory, SceneName, [3]);
        Assert.Null(await ArchiveModelIdleResolver.ResolveAsync(
            new(AssetBrowserCatalog.FromArchive(source), model.Reference), null, TestContext.Current.CancellationToken));
        Assert.Empty(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>Changed same-length executable bytes invalidate observed identity without granting unverified animation authority.</summary>
    /// <param name="bfbb">Whether evidence uses BFBB's distinct engine profile.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WrongRevisionBytesEnterTheFingerprintBeforeAnySceneRead(bool bfbb)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var model = source.Add(bfbb ? BfbbModelDirectory : ModelDirectory, bfbb ? BfbbModelName : ModelName, [1]);
        var evidence = new byte[bfbb ? Gr2ModelIdleBinding.BfbbExecutableLength : Gr2ModelIdleBinding.ExecutableLength];
        var executable = source.Add("", bfbb ? "sb3.exe" : "sb_lcp.exe", evidence);
        source.Add(SceneDirectory, SceneName, [2]);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var request = new ArchiveModelPreviewRequest(catalog, model.Reference);
        using var before = new SourceReadFingerprint(token);
        Assert.Null(await ArchiveModelIdleResolver.ResolveAsync(request,
            (reference, input) => before.ObserveReads(JsonSerializer.Serialize(reference, FixtureJson), input, catalog.GetEntry(reference).Length), token));
        Assert.Equal(executable.Reference, Assert.Single(source.Opened));
        Assert.Equal(1, before.Count);
        var beforeHash = before.Complete();
        Assert.NotNull(beforeHash);
        Assert.Equal(0, source.ActiveStreams);
        evidence[^1] = 1;
        source.Opened.Clear();
        using var after = new SourceReadFingerprint(token);
        Assert.Null(await ArchiveModelIdleResolver.ResolveAsync(request,
            (reference, input) => after.ObserveReads(JsonSerializer.Serialize(reference, FixtureJson), input, catalog.GetEntry(reference).Length), token));
        Assert.Equal(executable.Reference, Assert.Single(source.Opened));
        Assert.Equal(1, after.Count);
        var afterHash = after.Complete();
        Assert.NotNull(afterHash);
        Assert.NotEqual(beforeHash, afterHash);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Explicit reader options disable automatic evidence discovery even when their value requests rest.</summary>
    /// <param name="option">The existing explicit animation option.</param>
    /// <param name="value">The caller's retained choice.</param>
    [Theory]
    [InlineData(GrannyModelSourceOptions.OwnAnimationOption, "false")]
    [InlineData(GrannyModelSourceOptions.AnimationSourceOption, "Models/biologist/chosen.GR2")]
    public async Task ExplicitChoicesSkipAutomaticEvidence(string option, string value)
    {
        await using var source = new ArchiveModelTestSource();
        var model = source.Add(ModelDirectory, ModelName, [1]);
        source.Add("", "sb_lcp.exe", [2], Gr2ModelIdleBinding.ExecutableLength);
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), model.Reference,
            readerOptions: new Dictionary<string, string> { [option] = value });
        Assert.Null(await ArchiveModelIdleResolver.ResolveAsync(request,
            static (_, _) => throw new InvalidOperationException("Explicit selection must not inspect automatic evidence."),
            TestContext.Current.CancellationToken));
        Assert.Empty(source.Opened);
    }

    /// <summary>Cancellation before admission or immediately after opening closes all owned cursors and preserves the catalog owner.</summary>
    /// <param name="duringOpen">Whether cancellation occurs after the executable cursor has been created.</param>
    /// <param name="bfbb">Whether evidence uses BFBB's distinct engine profile.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CancellationRetiresOnlyOwnedReads(bool duringOpen, bool bfbb)
    {
        await using var source = new ArchiveModelTestSource();
        var model = source.Add(bfbb ? BfbbModelDirectory : ModelDirectory, bfbb ? BfbbModelName : ModelName, [1]);
        var executable = source.Add("", bfbb ? "sb3.exe" : "sb_lcp.exe",
            new byte[bfbb ? Gr2ModelIdleBinding.BfbbExecutableLength : Gr2ModelIdleBinding.ExecutableLength]);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (duringOpen) source.OnOpened = _ => cancellation.Cancel();
        else await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ArchiveModelIdleResolver.ResolveAsync(
            new(AssetBrowserCatalog.FromArchive(source), model.Reference), null, cancellation.Token));
        if (duringOpen) Assert.Equal(executable.Reference, Assert.Single(source.Opened));
        else Assert.Empty(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Evidence from another installation or an unsafe authored path cannot satisfy the selected model's local identity.</summary>
    /// <param name="directory">The selected model's authored directory.</param>
    /// <param name="executableDirectory">An unrelated or unsafe executable path.</param>
    [Theory]
    [InlineData("install-a/Models/biologist", "install-b")]
    [InlineData("Models/biologist", "../outside")]
    [InlineData("../Models/biologist", "")]
    [InlineData("C:/outside/Models/biologist", "")]
    public async Task OtherInstallAndUnsafePathsCannotProvideEvidence(string directory, string executableDirectory)
    {
        await using var source = new ArchiveModelTestSource();
        var model = source.Add(directory, ModelName, [1]);
        source.Add(executableDirectory, "sb_lcp.exe", [2], Gr2ModelIdleBinding.ExecutableLength);
        Assert.Null(await ArchiveModelIdleResolver.ResolveAsync(
            new(AssetBrowserCatalog.FromArchive(source), model.Reference), null, TestContext.Current.CancellationToken));
        Assert.Empty(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>Granny 1 uses the same exact installation evidence rule and never guesses an idle from a base-model filename.</summary>
    /// <param name="includeEvidence">Whether unverified bytes occupy the expected executable extent.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Granny1MissingOrUnverifiedEvidenceCannotAuthorizeIdle(bool includeEvidence)
    {
        await using var source = new ArchiveModelTestSource();
        var model = source.Add("grn", "jimmybase.grn", [1]);
        source.Add("grn", "jimmyidle.grn", [2]);
        ArchiveCatalogEntry? executable = null;
        if (includeEvidence) executable = source.Add("", "Neutron2.exe", new byte[1_327_104]);
        Assert.Null(await ArchiveModelIdleResolver.ResolveAsync(
            new(AssetBrowserCatalog.FromArchive(source), model.Reference), null, TestContext.Current.CancellationToken));
        if (includeEvidence) Assert.Equal(executable!.Reference, Assert.Single(source.Opened));
        else Assert.Empty(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>The actual Negatron executable authorizes the retained base-model occurrence's registered relative idle.</summary>
    [CorpusFact]
    public async Task VerifiedGranny1ArchiveUsesInstallationLocalRegistration()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "The measured Negatron installation is not staged.");
        var executablePath = build.File("Neutron2.exe");
        Assert.SkipUnless(executablePath is not null, "The measured Negatron executable is unavailable.");
        var token = TestContext.Current.CancellationToken;
        var bytes = await File.ReadAllBytesAsync(executablePath, token);
        await using var source = new ArchiveModelTestSource();
        var model = source.Add("installation/grn", "jimmybase.grn", [1]);
        var executable = source.Add("installation", "Neutron2.exe", bytes);
        var binding = Assert.IsType<ModelIdleBinding>(await ArchiveModelIdleResolver.ResolveAsync(
            new(AssetBrowserCatalog.FromArchive(source), model.Reference), null, token));
        Assert.Equal("installation/grn/jimmyidle.grn", binding.AnimationPath.Replace('\\', '/'));
        Assert.Equal("3AIJ", binding.OwnerIdentity);
        Assert.Equal("67ae58738ac508e7ec81ba4f25c8d4538ec34647383a70449c317faceefd4ceb", binding.ExecutableSha256);
        Assert.Equal(executable.Reference, Assert.Single(source.Opened));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>BFBB discovers both measured defaults without replacing explicit role choices or opening actor payloads.</summary>
    /// <param name="option">The independent explicit role, or null for source defaults.</param>
    /// <param name="value">The caller's choice, preserved for the operation to apply.</param>
    [CorpusTheory]
    [InlineData(null, null)]
    [InlineData(GrannyModelSourceOptions.OwnAnimationOption, "false")]
    [InlineData(GrannyModelSourceOptions.AnimationSourceOption, "chosen.gr2")]
    [InlineData(GrannyModelSourceOptions.BfbbOutfitSourceOption, "chosen-outfit.gr2")]
    public async Task BfbbDiscoveryKeepsDefaultsAvailableForIndependentExplicitRoles(string? option, string? value)
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipUnless(build is not null, "The measured BFBB installation is not staged.");
        var enginePath = build.File("sb3.exe");
        var scenePath = build.File("Scenes/bbmga01.scn3");
        Assert.SkipUnless(enginePath is not null && scenePath is not null, "The measured BFBB evidence is unavailable.");
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var model = source.Add("installation/" + BfbbModelDirectory, BfbbModelName, [1]);
        var engine = source.Add("installation", "sb3.exe", await File.ReadAllBytesAsync(enginePath, token));
        var scene = source.Add("installation/Scenes", "bbmga01.scn3", await File.ReadAllBytesAsync(scenePath, token));
        var outfit = source.Add("installation/" + BfbbModelDirectory, "outfit1_Model.GR2", [2]);
        var options = option is null ? null : new Dictionary<string, string> { [option] = value! };
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), model.Reference,
            readerOptions: options, readLifetime: new ModelReadLifetime());

        var binding = Assert.IsType<ModelIdleBinding>(await ArchiveModelIdleResolver.ResolveAsync(request, null, token));

        Assert.Equal("installation/Models/People/sb/SB_Idle1.GR2", binding.AnimationPath);
        Assert.Equal("installation/Models/People/sb/outfit1_Model.GR2", binding.InitialOutfitPath);
        Assert.Equal(Gr2ModelIdleBinding.BfbbProfile, binding.OwnerIdentity);
        if (option is not null) Assert.Equal(value, request.ReaderOptions[option]);
        Assert.Equal(new[] { engine.Reference, scene.Reference }, source.Opened);
        Assert.DoesNotContain(model.Reference, source.Opened);
        Assert.DoesNotContain(outfit.Reference, source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>The correct BFBB engine cannot borrow a qualifying player scene from another retained installation.</summary>
    [CorpusFact]
    public async Task BfbbOutfitEvidenceCannotCrossInstallationPrefix()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipUnless(build is not null, "The measured BFBB installation is not staged.");
        var enginePath = build.File("sb3.exe");
        var scenePath = build.File("Scenes/bbmga01.scn3");
        Assert.SkipUnless(enginePath is not null && scenePath is not null, "The measured BFBB evidence is unavailable.");
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var model = source.Add("installation-a/" + BfbbModelDirectory, BfbbModelName, [1]);
        var engine = source.Add("installation-a", "sb3.exe", await File.ReadAllBytesAsync(enginePath, token));
        source.Add("installation-b/Scenes", "bbmga01.scn3", await File.ReadAllBytesAsync(scenePath, token));

        Assert.Null(await ArchiveModelIdleResolver.ResolveAsync(
            new(AssetBrowserCatalog.FromArchive(source), model.Reference), null, token));
        Assert.Equal(engine.Reference, Assert.Single(source.Opened));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Real measured executable and scene bytes authorize a source-relative idle; duplicate scene evidence remains ambiguous.</summary>
    /// <param name="game">The original installation supplying the retained evidence.</param>
    /// <param name="executableName">The exact engine basename.</param>
    /// <param name="modelDirectory">The actor's source-relative model directory.</param>
    /// <param name="modelName">The original selected model name.</param>
    /// <param name="clipName">The measured engine-default animation name.</param>
    /// <param name="sceneDirectory">The source-relative declaration directory.</param>
    /// <param name="sceneName">The scene that declares the default NPC role.</param>
    /// <param name="profile">The expected measured idle identity.</param>
    [CorpusTheory]
    [InlineData(AweGame.LightsCameraPants, "sb_lcp.exe", ModelDirectory, ModelName, "biologist_idle1.GR2", SceneDirectory, SceneName, Gr2ModelIdleBinding.Profile)]
    [InlineData(AweGame.LightsCameraPants, "sb_lcp.exe", "Models/NewsReporter", "reporter_model.GR2", "reporter_idle1.GR2", "scenes/L3C_jellyCon", "JC_report.sb5",
        "lcp-newsreporter-default-idle1-v1")]
    [InlineData(AweGame.BattleForBikiniBottom, "sb3.exe", BfbbModelDirectory, BfbbModelName, "SB_Idle1.GR2", "Scenes", "bbmga01.scn3",
        Gr2ModelIdleBinding.BfbbProfile)]
    public async Task VerifiedArchiveIdleMatchesModelsPoseAndRejectsDuplicateScene(AweGame game, string executableName, string modelDirectory, string modelName,
        string clipName, string sceneDirectory, string sceneName, string profile)
    {
        var build = paths.Build(game);
        Assert.SkipUnless(build is not null, "The measured installation is not staged.");
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        ArchiveCatalogEntry? selected = null;
        byte[]? sceneEvidence = null;
        byte[]? idleBytes = null;
        var idlePath = modelDirectory + "/" + clipName;
        var originals = new List<string> { executableName, modelDirectory + "/" + modelName, idlePath,
            sceneDirectory + "/" + sceneName };
        if (game == AweGame.BattleForBikiniBottom)
            originals.AddRange([modelDirectory + "/outfit1_Model.GR2", modelDirectory + "/outfit1_Model.omt",
                modelDirectory + "/SB_Model.omt"]);
        foreach (var relative in originals)
        {
            var path = build.File(relative);
            Assert.SkipUnless(path is not null, "The measured executable, model, idle or scene is unavailable.");
            var bytes = await File.ReadAllBytesAsync(path, token);
            var entry = source.Add(Path.GetDirectoryName(relative)!.Replace('\\', '/'), Path.GetFileName(relative), bytes);
            if (relative == modelDirectory + "/" + modelName) selected = entry;
            if (relative == sceneDirectory + "/" + sceneName) sceneEvidence = bytes;
            if (relative == idlePath) idleBytes = bytes;
        }
        var lifetime = new ModelReadLifetime();
        var request = new ArchiveModelPreviewRequest(AssetBrowserCatalog.FromArchive(source), selected!.Reference,
            readLifetime: lifetime);
        var binding = Assert.IsType<ModelIdleBinding>(await ArchiveModelIdleResolver.ResolveAsync(request, null, token));
        Assert.Equal(idlePath, binding.AnimationPath.Replace('\\', '/'));
        Assert.False(Path.IsPathFullyQualified(binding.AnimationPath));
        Assert.Equal(profile, binding.OwnerIdentity);
        Assert.Equal(game == AweGame.BattleForBikiniBottom ? Gr2ModelIdleBinding.BfbbExecutableRevision : Gr2ModelIdleBinding.ExecutableRevision,
            binding.ExecutableSha256);
        var operation = new ArchiveModelThumbnailOperation(new ModelMemoryGate(static () => new ModelMemorySample(64L * 1024 * 1024 * 1024)));
        var artwork = await operation.ExecuteAsync(request, token);
        var artworkBinding = Assert.IsType<ModelIdleBinding>(artwork.IdleBinding);
        Assert.Equal(binding.AnimationPath, artworkBinding.AnimationPath);
        Assert.Equal(binding.OwnerIdentity, artworkBinding.OwnerIdentity);
        Assert.Equal(binding.ExecutableSha256, artworkBinding.ExecutableSha256);
        Assert.Null(artwork.UnavailableIdlePath);
        Assert.NotNull(artwork.ContentHash);
        Assert.Equal(0, Assert.IsType<ModelThumbnailAnimation>(artwork.Animation).ClipIndex);
        var models = ModelPreviewBuilder.PrepareThumbnail(new(ModelSource.Granny2,
            build.File(modelDirectory + "/" + modelName)!, profile), build.InstalledDir, token);
        Assert.NotNull(models.IdleBinding);
        var modelsScene = Assert.IsType<ModelDocument>(models.Model.SharedScene);
        var archiveScene = Assert.IsType<ModelDocument>(artwork.Model.SharedScene);
        Assert.Equal(game == AweGame.BattleForBikiniBottom ? "awt.bfbb.appearance" : "awt.gr2", archiveScene.SourceFormat);
        if (game == AweGame.BattleForBikiniBottom)
        {
            Assert.Equal(modelDirectory + "/outfit1_Model.GR2", artworkBinding.InitialOutfitPath);
            using var metadata = JsonDocument.Parse(archiveScene.ExtrasJson!);
            var composition = metadata.RootElement.GetProperty("multitoolComposition");
            var basePlacement = Assert.Single(composition.GetProperty("placements").EnumerateArray(),
                placement => placement.GetProperty("identity").GetString() == "base");
            var baseSource = composition.GetProperty("sources")[basePlacement.GetProperty("source").GetInt32()];
            Assert.Equal(Gr2ModelIdleBinding.BfbbModelRevision, baseSource.GetProperty("sourceProvenance").GetProperty("sha256").GetString());
            Assert.Null(ModelPortraitBinding.TryCreate(archiveScene, token));
            foreach (var native in new[] { modelsScene, archiveScene })
            {
                var tracks = Assert.Single(native.Animations).MatrixTracks;
                Assert.NotEmpty(tracks);
                Assert.All(tracks, track =>
                {
                    Assert.Equal(SceneMatrixInterpolation.Granny2Srt, track.Interpolation);
                    Assert.NotNull(track.Granny2Srt);
                });
            }
        }
        else Assert.IsType<PortraitAnatomyBinding>(ModelPortraitBinding.TryCreate(archiveScene, token));
        var physicalPositions = Positions(modelsScene, token);
        Assert.NotEmpty(physicalPositions);
        Assert.All(physicalPositions, position => Assert.True(float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z)));
        Assert.Equal(physicalPositions, Positions(archiveScene, token, game == AweGame.BattleForBikiniBottom ? "base" : null));
        if (game == AweGame.BattleForBikiniBottom)
            Assert.NotEmpty(Positions(archiveScene, token, "outfit"));
        Assert.Equal(0, source.ActiveStreams);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
        Assert.False(source.Disposed);
        source.Add(modelDirectory, clipName, idleBytes!);
        var ambiguousClip = await operation.ExecuteAsync(new(request.Source, request.Reference,
            readLifetime: new ModelReadLifetime()), token);
        Assert.Null(ambiguousClip.IdleBinding);
        Assert.Equal(idlePath, ambiguousClip.UnavailableIdlePath);
        Assert.Null(ambiguousClip.Animation);
        Assert.Empty(Assert.IsType<ModelDocument>(ambiguousClip.Model.SharedScene).Animations);
        Assert.NotEqual(artwork.ContentHash, ambiguousClip.ContentHash);
        Assert.Equal(0, source.ActiveStreams);
        source.Add(sceneDirectory, sceneName, sceneEvidence!);
        Assert.Null(await ArchiveModelIdleResolver.ResolveAsync(request, null, token));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Evaluates all actual idle vertices in stable placed-instance order without capture or rendering approximations.</summary>
    /// <param name="scene">The complete retained model and single verified idle clip.</param>
    /// <param name="token">Cancellation during pose preparation and evaluation.</param>
    /// <param name="placement">Optional exact composition placement whose original node range is compared.</param>
    /// <returns>Every world-space vertex at the cached idle's initial time.</returns>
    private static Vector3[] Positions(ModelDocument scene, CancellationToken token, string? placement = null)
    {
        var nodeOffset = 0;
        var nodeCount = scene.Nodes.Count;
        if (placement is not null)
        {
            using var metadata = JsonDocument.Parse(scene.ExtrasJson!);
            var map = Assert.Single(metadata.RootElement.GetProperty("multitoolComposition").GetProperty("placements").EnumerateArray(),
                candidate => candidate.GetProperty("identity").GetString() == placement);
            var nodes = map.GetProperty("ranges").GetProperty("nodes");
            nodeOffset = nodes[0].GetInt32();
            nodeCount = nodes[1].GetInt32();
        }
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateClip(pose, 0, 0, token);
        return Enumerable.Range(0, pose.Instances.Count)
            .Where(index => pose.Instances[index].NodeIndex >= nodeOffset && pose.Instances[index].NodeIndex - nodeOffset < nodeCount)
            .SelectMany(index => pose.GetWorldPositions(index).ToArray()).ToArray();
    }
}
