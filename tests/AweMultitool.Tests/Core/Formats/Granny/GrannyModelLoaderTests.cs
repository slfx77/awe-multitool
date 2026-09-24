using System.Diagnostics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Acceptance gates for the shared Granny-to-render-document entry point.</summary>
public sealed class GrannyModelLoaderTests(TestPaths paths)
{
    /// <summary>Source replacement cancels direct and compatibility loading and browser inspection before a missing input is opened.</summary>
    [Fact]
    public void CanceledSourceRejectsLoadingAndInspectionBeforeOpeningInput()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.grn");
        Assert.Equal(cancellation.Token, Assert.Throws<OperationCanceledException>(() =>
            GrannyModelLoader.Load(path, cancellationToken: cancellation.Token)).CancellationToken);
        Assert.Equal(cancellation.Token, Assert.Throws<OperationCanceledException>(() =>
            GrannyModelLoader.LoadPrepared(path, cancellationToken: cancellation.Token)).CancellationToken);
        Assert.Equal(cancellation.Token, Assert.Throws<OperationCanceledException>(() =>
            GrannyModelLoader.Inspect(path, cancellation.Token)).CancellationToken);
    }

    [Fact]
    public void ConflictingAnimationSelectionsAreRejectedBeforeReadingTheModel()
    {
        var exception = Assert.Throws<ArgumentException>(() => GrannyModelLoader.Load(
            "not-present.grn",
            true,
            "not-present.gr2", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("cannot use", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [CorpusFact]
    public void Granny1OwnAnimationRemainsAnExplicitChoice()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "Jimmy vs Negatron is not staged.");
        var path = build.File("grn/jimmyscratch.grn");
        var basePath = build.File("grn/jimmybase.grn");
        Assert.SkipUnless(path is not null && basePath is not null,
            "The Jimmy base and scratch files are not staged.");
        var textures = new GrannyTextureLibrary(build.InstalledDir);

        var info = GrannyModelLoader.Inspect(path, TestContext.Current.CancellationToken);
        Assert.False(info.IsGranny2);
        Assert.True(info.HasModel);
        Assert.True(info.HasOwnAnimation);

        var still = GrannyModelLoader.Load(path, textures);
        var animated = GrannyModelLoader.Load(path, textures, true);

        Assert.NotNull(still);
        Assert.Empty(still.SkeletalAnimations);
        Assert.NotNull(animated);
        Assert.Single(animated.SkeletalAnimations);
        Assert.Throws<InvalidDataException>(() => GrannyModelLoader.Load(
            basePath, textures, true));
    }

    [CorpusFact]
    public void Granny2AnimationOnlyFileIsNotOfferedAndPairingIsExplicit()
    {
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "Lights Camera Pants is not staged.");
        var modelPath = build.File("Models/biologist/biologist_model.GR2");
        var animationPath = build.File("Models/biologist/biologist_idle1.GR2");
        Assert.SkipUnless(modelPath is not null && animationPath is not null,
            "The biologist model and animation are not staged.");
        var textures = new GrannyTextureLibrary(build.InstalledDir);

        var modelInfo = GrannyModelLoader.Inspect(modelPath, TestContext.Current.CancellationToken);
        var animationInfo = GrannyModelLoader.Inspect(animationPath, TestContext.Current.CancellationToken);
        Assert.True(modelInfo.IsGranny2);
        Assert.True(modelInfo.HasModel);
        Assert.True(animationInfo.IsGranny2);
        Assert.False(animationInfo.HasModel);

        var still = GrannyModelLoader.Load(modelPath, textures);
        var animated = GrannyModelLoader.Load(
            modelPath, textures, animationPath: animationPath);

        Assert.NotNull(still);
        Assert.Empty(still.SkeletalAnimations);
        Assert.NotNull(animated);
        var clip = Assert.Single(animated.SkeletalAnimations);
        Assert.Equal(28, clip.Tracks.Count);
    }

    /// <summary>
    ///     The browser's structural probe and the complete builders agree for every well-formed file,
    ///     so scanning cannot silently omit a valid untextured model or offer an animation-only helper.
    ///     Malformed model inputs are intentionally outside this equality gate.
    /// </summary>
    [CorpusFact]
    public void InspectMatchesTheBuildersAcrossTheGrannyCorpus()
    {
        Assert.SkipUnless(paths.GrannyGames.Count == 2 && paths.Gr2Games.Count == 5,
            "The Granny 1 and Granny 2 games are not staged.");

        var mismatches = new List<string>();
        var malformed = 0;
        var inspected = 0;
        var scanTime = TimeSpan.Zero;

        foreach (var build in paths.GrannyGames)
        {
            foreach (var path in build.Grn1Files)
            {
                var watch = Stopwatch.StartNew();
                var info = GrannyModelLoader.Inspect(path, TestContext.Current.CancellationToken);
                watch.Stop();
                scanTime += watch.Elapsed;
                inspected++;

                var file = GrannyFile.Parse(File.ReadAllBytes(path), Path.GetFileName(path));
                var hasDocument = GrnModelBuilder.Build(
                    file, Path.GetFileNameWithoutExtension(path)) is not null;
                if (info.IsGranny2 || info.HasModel != hasDocument)
                {
                    mismatches.Add($"{build.Game}|{Path.GetRelativePath(build.InstalledDir, path)}|" +
                                   $"inspect={info.HasModel}|build={hasDocument}");
                }
            }
        }

        foreach (var build in paths.Gr2Games)
        {
            foreach (var path in build.Gr2Files)
            {
                var watch = Stopwatch.StartNew();
                var info = GrannyModelLoader.Inspect(path, TestContext.Current.CancellationToken);
                watch.Stop();
                scanTime += watch.Elapsed;
                inspected++;

                LegacyModelDocument? document;
                try
                {
                    var data = File.ReadAllBytes(path);
                    var tree = Gr2TypeTree.Parse(Gr2Container.Parse(data, Path.GetFileName(path)));
                    document = Gr2ModelBuilder.Build(tree, Path.GetFileNameWithoutExtension(path));
                }
                catch (InvalidDataException)
                {
                    malformed++;
                    continue;
                }

                if (!info.IsGranny2 || info.HasModel != document is not null)
                {
                    mismatches.Add($"{build.Game}|{Path.GetRelativePath(build.InstalledDir, path)}|" +
                                   $"inspect={info.HasModel}|build={document is not null}");
                }
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"GrannyModelLoader.Inspect: {inspected:N0} files in {scanTime.TotalSeconds:F3}s; " +
            $"{malformed} malformed Granny 2 model input(s) excluded from parity.");
        Assert.True(mismatches.Count == 0,
            "Inspect/builder mismatch(es): " + string.Join("; ", mismatches.Take(20)));
    }
}
