// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Numerics;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.CommandLine;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks literal capture recipes and the actual registered outfit reader without starting a renderer.</summary>
public sealed class BfbbCaptureOptionsTests(TestPaths paths)
{
    private static readonly string[] LooseOccurrenceArguments = ["missing.gr2", "--bfbb-outfit-source", "./outfits/coat.gr2",
        "--bfbb-outfit-occurrence", "entry:'$` 7"];
    private static readonly string[] OrphanOccurrenceArguments = ["missing.gr2", "--bfbb-outfit-occurrence", "entry:1"];

    /// <summary>Independent PowerShell goldens and real command tokens preserve both animation choices and literal paths.</summary>
    /// <param name="ownAnimation">Whether the existing capture option selects the model's own clips.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CopiedOutfitOptionsRetainLiteralPathsAndAnimation(bool ownAnimation)
    {
        const string root = "C:/games/AWE's $`actor";
        const string input = "C:/games/AWE's $`actor/Models/body.gr2";
        const string outfit = "./Outfits/coat's $`name.gr2";
        const string clip = "C:/games/AWE's $`actor/Clips/idle's $`clip.gr2";
        var options = Options(outfit);
        var original = options.ToArray();
        var legacy = ownAnimation ? "--animate" : "--animation 'C:/games/AWE''s $`actor/Clips/idle''s $`clip.gr2'";
        var expected = ownAnimation
            ? "--animate --source-root 'C:/games/AWE''s $`actor' --bfbb-outfit-source './Outfits/coat''s $`name.gr2'"
            : "--animation 'C:/games/AWE''s $`actor/Clips/idle''s $`clip.gr2' --source-root 'C:/games/AWE''s $`actor' --bfbb-outfit-source './Outfits/coat''s $`name.gr2'";

        var switches = NativeCaptureCommand.AppendOutfitOptions(legacy, root, options);

        Assert.Equal(expected, switches);
        Assert.Equal(original, options.ToArray());
        var state = State();
        var recipe = new NativeCaptureCommand(input, switches).Format(state);
        Assert.StartsWith("capture 'C:/games/AWE''s $`actor/Models/body.gr2' " + expected +
            " --renderer native --view-state '", recipe);
        Assert.EndsWith("' -o capture.png", recipe);

        // These are the literal shell values, not a second parser for the generated PowerShell text.
        var arguments = new List<string> { input, "--source-root", root, "--bfbb-outfit-source", outfit,
            "--renderer", "native", "--view-state", SceneCaptureStateJson.ToJson(state), "-o", "capture.png" };
        if (ownAnimation) { arguments.Add("--animate"); }
        else { arguments.Add("--animation"); arguments.Add(clip); }
        var command = CaptureCommand.Create();
        var parsed = command.Parse(arguments.ToArray());
        Assert.Empty(parsed.Errors);
        Assert.Equal(input, parsed.GetValue((Argument<string>)command.Arguments[0]));
        Assert.Equal(root, parsed.GetValue(Option<string?>(command, "--source-root")));
        Assert.Equal(outfit, parsed.GetValue(Option<string?>(command, "--bfbb-outfit-source")));
        Assert.Equal("native", parsed.GetValue(Option<string>(command, "--renderer")));
        Assert.Equal(ownAnimation, parsed.GetValue(Option<bool>(command, "--animate")));
        Assert.Equal(ownAnimation ? null : clip, parsed.GetValue(Option<string?>(command, "--animation")));
        Assert.Equal(SceneCaptureStateJson.ToJson(state),
            SceneCaptureStateJson.ToJson(Assert.IsType<SceneCaptureState>(parsed.GetValue(Option<SceneCaptureState?>(command, "--view-state")))));

        var captured = CaptureCommand.CaptureReaderOptions(
            new CaptureCommand.CaptureAnimation(ownAnimation, ownAnimation ? null : clip, 0), options, input, root);
        Assert.Equal(outfit, captured[GrannyModelSourceOptions.BfbbOutfitSourceOption]);
        Assert.Equal(ownAnimation ? "true" : "false", captured[GrannyModelSourceOptions.OwnAnimationOption]);
        if (ownAnimation) { Assert.False(captured.ContainsKey(GrannyModelSourceOptions.AnimationSourceOption)); }
        else { Assert.Equal("./Clips/idle's $`clip.gr2", captured[GrannyModelSourceOptions.AnimationSourceOption]); }
        options[GrannyModelSourceOptions.BfbbOutfitSourceOption] = "./replacement.gr2";
        Assert.Equal(outfit, captured[GrannyModelSourceOptions.BfbbOutfitSourceOption]);
        var mutable = Assert.IsAssignableFrom<IDictionary<string, string>>(captured);
        Assert.Throws<NotSupportedException>(() => mutable[GrannyModelSourceOptions.BfbbOutfitSourceOption] = "./redirect.gr2");
    }

    /// <summary>Omitting an outfit returns the exact existing option text, including null and whitespace.</summary>
    /// <param name="legacy">Existing application-generated source switches.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(" \t ")]
    [InlineData("--animation 'old clip.gr2'")]
    public void OmittedOutfitLeavesLegacyRecipeUntouched(string? legacy)
    {
        Assert.Equal(legacy, NativeCaptureCommand.AppendOutfitOptions(legacy, "", new Dictionary<string, string>()));
    }

    /// <summary>Omitted timeline options remain absent so source-qualified defaults can resolve independently of an outfit override.</summary>
    /// <param name="explicitOutfit">Whether only the outfit role was chosen by the caller.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OmittedAnimationDoesNotDisableSourceDefault(bool explicitOutfit)
    {
        var options = explicitOutfit ? Options("./outfits/chosen.gr2") : new Dictionary<string, string>();
        var captured = CaptureCommand.CaptureReaderOptions(new(false, null, 0), options,
            Path.Combine("game", "Models", "People", "sb", "SB_Model.GR2"), Path.GetFullPath("game"));

        Assert.False(captured.ContainsKey(GrannyModelSourceOptions.OwnAnimationOption));
        Assert.False(captured.ContainsKey(GrannyModelSourceOptions.AnimationSourceOption));
        Assert.False(captured.ContainsKey(GrannyModelSourceOptions.AnimationOccurrenceOption));
        Assert.Equal(explicitOutfit ? 1 : 0, captured.Count);
        if (explicitOutfit) Assert.Equal("./outfits/chosen.gr2", captured[GrannyModelSourceOptions.BfbbOutfitSourceOption]);
    }

    /// <summary>A copied Bind pose is an explicit rest choice while outfit discovery remains available.</summary>
    [Fact]
    public void BindPoseCapturesExplicitRestWithoutAnOutfitOverride()
    {
        var root = Path.GetFullPath("game");
        var input = Path.Combine(root, "Models", "People", "sb", "SB_Model.GR2");
        var command = CaptureCommand.Create();
        var parsed = command.Parse([input, "--bind-pose", "--renderer", "native"]);
        Assert.Empty(parsed.Errors);
        Assert.True(parsed.GetValue(Option<bool>(command, "--bind-pose")));
        var animation = new CaptureCommand.CaptureAnimation(false, null, 0, BindPose: true);
        Assert.Equal(root, CaptureCommand.DefaultBfbbSourceRoot(input, "native", animation, null));
        var captured = CaptureCommand.CaptureReaderOptions(animation, new Dictionary<string, string>(), input, root);
        var selection = Assert.Single(captured);
        Assert.Equal(GrannyModelSourceOptions.OwnAnimationOption, selection.Key);
        Assert.Equal("false", selection.Value);
        Assert.NotNull(CaptureCommand.ValidateRequest("model.glb", "capture.png", null, null, null,
            0, 0, 50, 320, 200, default, animation, true));
    }

    /// <summary>The parser rejects contradictory clip and rest choices before any input opens.</summary>
    /// <param name="own">Whether the contradiction selects own clips rather than an external clip.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BindPoseRejectsAnimationChoices(bool own)
    {
        var arguments = new List<string> { "model.gr2", "--bind-pose" };
        if (own) arguments.Add("--animate");
        else arguments.AddRange(["--animation", "idle.gr2"]);
        var parsed = CaptureCommand.Create().Parse(arguments.ToArray());
        Assert.Single(parsed.Errors);
        Assert.Contains("--bind-pose", parsed.Errors[0].Message, StringComparison.Ordinal);
    }

    /// <summary>The existing measured path profile chooses its installation rather than the model's immediate directory.</summary>
    [Fact]
    public void DefaultAppearanceRootUsesMeasuredInstallationBoundary()
    {
        var root = Path.GetFullPath(Path.Combine("games", "BFBB's $` build"));
        var input = Path.Combine(root, "Models", "People", "sb", "SB_Model.GR2");
        var options = new Dictionary<string, string>();

        Assert.True(BfbbModelCapture.TryGetDefaultSourceRoot(input, out var actual));
        Assert.Equal(root, actual);
        Assert.Null(BfbbModelCapture.ValidateSelection(input, options));
        Assert.Equal(root, CaptureCommand.DefaultBfbbSourceRoot(input, "native", new(false, null, 0), null));
        Assert.Equal(root, CaptureCommand.DefaultBfbbSourceRoot(input, "auto", new(false, null, 0), null));
        Assert.Null(CaptureCommand.DefaultBfbbSourceRoot(input, "web", new(false, null, 0), null));
        Assert.Null(CaptureCommand.ValidateOutfitRequest(input, "native", root, options));
        Assert.Null(CaptureCommand.ValidateOutfitRequest(input, "auto", root, options));
        Assert.NotNull(CaptureCommand.ValidateOutfitRequest(input, "web", root, options));
        Assert.NotNull(CaptureCommand.ValidateOutfitRequest(input, "native", " ", options));

        var declared = Path.Combine(root, "Models");
        Assert.Equal(declared, CaptureCommand.DefaultBfbbSourceRoot(input, "native", new(false, null, 0), declared));
        var command = CaptureCommand.Create();
        var parsed = command.Parse([input, "--source-root", root, "--renderer", "native"]);
        Assert.Empty(parsed.Errors);
        Assert.Equal(root, parsed.GetValue(Option<string?>(command, "--source-root")));
        Assert.Null(parsed.GetValue(Option<string?>(command, "--bfbb-outfit-source")));
    }

    /// <summary>A familiar basename, another measured actor, or a standalone clip cannot invent BFBB appearance discovery.</summary>
    /// <param name="relative">A nonmatching source path that must retain ordinary capture routing.</param>
    [Theory]
    [InlineData("Models/People/sb/SB_Idle1.GR2")]
    [InlineData("Models/People/sb/outfit1_Model.GR2")]
    [InlineData("Models/People/other/SB_Model.GR2")]
    [InlineData("OtherModels/People/sb/SB_Model.GR2")]
    [InlineData("Models/People/sb/SB_Model.grn")]
    [InlineData("Models/biologist/biologist_model.GR2")]
    public void OtherModelPathsRetainOrdinaryCaptureRouting(string relative)
    {
        var input = Path.GetFullPath(relative.Replace('/', Path.DirectorySeparatorChar));
        Assert.False(BfbbModelCapture.TryGetDefaultSourceRoot(input, out var root));
        Assert.Empty(root);
        Assert.Null(CaptureCommand.DefaultBfbbSourceRoot(input, "native", new(false, null, 0), null));
        Assert.Null(CaptureCommand.ValidateOutfitRequest(input, "native", null, new Dictionary<string, string>()));
    }

    /// <summary>In-source clip choices retain default outfit discovery while external standalone clips keep physical capture.</summary>
    [Fact]
    public void ExplicitAnimationKeepsItsOriginalSourceBoundary()
    {
        var root = Path.GetFullPath("game");
        var input = Path.Combine(root, "Models", "People", "sb", "SB_Model.GR2");
        var inside = new CaptureCommand.CaptureAnimation(false, Path.Combine(root, "Clips", "chosen.gr2"), 0.25);
        var outside = new CaptureCommand.CaptureAnimation(false, Path.GetFullPath(Path.Combine("external", "standalone.gr2")), 0.25);
        Assert.Equal(root, CaptureCommand.DefaultBfbbSourceRoot(input, "native", inside, null));
        var options = CaptureCommand.CaptureReaderOptions(inside, new Dictionary<string, string>(), input, root);
        Assert.Equal("./Clips/chosen.gr2", options[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.False(options.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption));
        Assert.Null(CaptureCommand.DefaultBfbbSourceRoot(input, "native", outside, null));
        Assert.Equal(root, CaptureCommand.DefaultBfbbSourceRoot(input, "native", outside, root));
        Assert.Throws<ArgumentException>(() => CaptureCommand.CaptureReaderOptions(outside, new Dictionary<string, string>(), input, root));
    }

    /// <summary>The retained CLI continuation receives the original actor's complete default outfit and native idle before source retirement.</summary>
    [CorpusFact]
    public async Task OriginalBfbbDefaultCapturePreparesOutfitAndNativeIdle()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipUnless(build is not null, "The measured BFBB installation is not staged.");
        const string directory = "Models/People/sb";
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        ArchiveCatalogEntry? selected = null;
        foreach (var relative in new[] { "sb3.exe", "Scenes/bbmga01.scn3", directory + "/SB_Model.GR2",
                     directory + "/SB_Model.omt", directory + "/SB_Idle1.GR2", directory + "/outfit1_Model.GR2",
                     directory + "/outfit1_Model.omt" })
        {
            var path = build.File(relative);
            Assert.SkipUnless(path is not null, "The original BFBB appearance inputs are unavailable.");
            var entry = source.Add(Path.GetDirectoryName(relative)!.Replace('\\', '/'), Path.GetFileName(relative),
                await File.ReadAllBytesAsync(path, token));
            if (relative == directory + "/SB_Model.GR2") selected = entry;
        }
        await using var owner = new ModelExportInputOwner(source);
        var called = false;
        var result = await BfbbModelCapture.RunOwnedAsync(AssetBrowserCatalog.FromArchive(source), selected!.Reference,
            owner, new Dictionary<string, string>(), (prepared, cancellation) =>
            {
                cancellation.ThrowIfCancellationRequested();
                called = true;
                Assert.False(source.Disposed);
                var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
                Assert.Equal("awt.bfbb.appearance", scene.SourceFormat);
                using var metadata = JsonDocument.Parse(scene.ExtrasJson!);
                var placements = metadata.RootElement.GetProperty("multitoolComposition").GetProperty("placements");
                Assert.Contains(placements.EnumerateArray(), value => value.GetProperty("identity").GetString() == "base");
                Assert.Contains(placements.EnumerateArray(), value => value.GetProperty("identity").GetString() == "outfit");
                var tracks = Assert.Single(scene.Animations).MatrixTracks;
                Assert.NotEmpty(tracks);
                Assert.All(tracks, track =>
                {
                    Assert.Equal(SceneMatrixInterpolation.Granny2Srt, track.Interpolation);
                    Assert.NotNull(track.Granny2Srt);
                });
                Assert.Null(ModelPortraitBinding.RequireCaptureBinding(scene, cancellation));
                AweMultitool.Tests.Core.Formats.Granny.BfbbPortraitBindingTests.AssertPose(scene);
                return Task.FromResult(73);
            }, AmpleGate(), token);

        Assert.Equal(73, result);
        Assert.True(called);
        Assert.Equal(0, source.ActiveStreams);
        Assert.True(source.Disposed);
    }

    /// <summary>The actual native portrait gate still refuses a source without qualified authored anatomy.</summary>
    [Fact]
    public void PortraitCaptureAdmissionRejectsUnknownSource()
    {
        var scene = new ModelDocument("unknown", "source", [], [], []);
        var failure = Assert.Throws<NotSupportedException>(() =>
            ModelPortraitBinding.RequireCaptureBinding(scene, TestContext.Current.CancellationToken));
        Assert.Equal("--portrait requires supported Granny 1/2 authored face or head-region anatomy; this source has no supported binding.", failure.Message);
    }

    /// <summary>Cancellation reaches the caller unchanged before any source anatomy is inspected.</summary>
    [Fact]
    public void PortraitCaptureAdmissionPreservesCancellation()
    {
        var scene = new ModelDocument("unknown", "source", [], [], []);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();
        var failure = Assert.Throws<OperationCanceledException>(() =>
            ModelPortraitBinding.RequireCaptureBinding(scene, cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
    }

    /// <summary>Qualified BFBB source identity cannot turn missing authored palette data into a generic unsupported fallback.</summary>
    [Fact]
    public void PortraitCaptureAdmissionRejectsMalformedQualifiedBfbb()
    {
        const string digest = "27fccfd74e8c26097cf6c3b9a87bc06108760a1de6f9c3ddfe47823b99b3bf65";
        var scene = new ModelDocument("Granny2", "original", [], [], [], sourceIdentity: digest,
            sourceBasis: new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ, SceneHandedness.RightHanded,
                normalizedByReader: true))
            { SourceProvenance = new SceneSourceProvenance("same-label", digest) };
        var failure = Assert.Throws<InvalidDataException>(() =>
            ModelPortraitBinding.RequireCaptureBinding(scene, TestContext.Current.CancellationToken));
        Assert.Equal("BFBB portrait region: A standalone base must have its original single palette.", failure.Message);
    }

    /// <summary>A copied occurrence stays literal, but loose capture explicitly refuses it before touching a missing input.</summary>
    [Fact]
    public async Task LooseOccurrenceIsPreservedInRecipeAndRefusedBeforeInputAccess()
    {
        var options = Options("./outfits/coat.gr2");
        options.Add(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption, "entry:'$` 7");
        Assert.Equal("--source-root 'C:/root' --bfbb-outfit-source './outfits/coat.gr2' --bfbb-outfit-occurrence 'entry:''$` 7'",
            NativeCaptureCommand.AppendOutfitOptions(null, "C:/root", options));
        var command = CaptureCommand.Create();
        var parsed = command.Parse(LooseOccurrenceArguments);
        Assert.Empty(parsed.Errors);
        Assert.Equal("entry:'$` 7", parsed.GetValue(Option<string?>(command, "--bfbb-outfit-occurrence")));
        Assert.Contains("not supported by loose-folder capture",
            CaptureCommand.ValidateOutfitRequest("missing.gr2", "native", null, options), StringComparison.Ordinal);
        var called = false;
        var failure = await Assert.ThrowsAsync<ArgumentException>(() => BfbbModelCapture.RunAsync("missing.gr2", null,
            options, (_, _) => { called = true; return Task.FromResult(0); }, TestContext.Current.CancellationToken));
        Assert.Equal("readerOptions", failure.ParamName);
        Assert.Contains("not supported by loose-folder capture", failure.Message, StringComparison.Ordinal);
        Assert.False(called);
    }

    /// <summary>Source-family refusal happens before file lookup, without changing ordinary capture's format support.</summary>
    /// <param name="input">A deliberately nonexistent source in a different supported capture family.</param>
    [Theory]
    [InlineData("missing.grn")]
    [InlineData("missing.ase")]
    [InlineData("missing.omt")]
    [InlineData("missing.glb")]
    public async Task ExplicitOutfitRejectsOtherFamiliesBeforeInputAccess(string input)
    {
        var options = Options("./outfits/coat.gr2");
        Assert.Contains("Granny 2 .gr2", CaptureCommand.ValidateOutfitRequest(input, "auto", null, options), StringComparison.Ordinal);
        var called = false;
        var failure = await Assert.ThrowsAsync<ArgumentException>(() => BfbbModelCapture.RunAsync(input, null, options,
            (_, _) => { called = true; return Task.FromResult(0); }, TestContext.Current.CancellationToken));
        Assert.Equal("readerOptions", failure.ParamName);
        Assert.Contains("Granny 2 .gr2", failure.Message, StringComparison.Ordinal);
        Assert.False(called);
    }

    /// <summary>The actual parser rejects an orphan occurrence, and web replay cannot silently drop an explicit outfit.</summary>
    [Fact]
    public void OrphanOccurrenceAndWebReplayRemainUsageFailures()
    {
        var parsed = CaptureCommand.Create().Parse(OrphanOccurrenceArguments);
        Assert.Contains(parsed.Errors, static error => error.Message == "--bfbb-outfit-occurrence requires --bfbb-outfit-source.");
        Assert.Throws<ArgumentException>(() => NativeCaptureCommand.AppendOutfitOptions(null, "C:/root",
            new Dictionary<string, string> { [GrannyModelSourceOptions.BfbbOutfitOccurrenceOption] = "entry:1" }));
        Assert.Contains("requires native rendering", CaptureCommand.ValidateOutfitRequest("missing.gr2", "web", null,
            Options("./outfits/coat.gr2")), StringComparison.Ordinal);
        Assert.Contains("requires --bfbb-outfit-source", CaptureCommand.ValidateOutfitRequest("missing.gr2", "native", "C:/root",
            new Dictionary<string, string>()), StringComparison.Ordinal);
    }

    /// <summary>The real registered reader snapshots options before probing and keeps its original source through awaited capture.</summary>
    [Fact]
    public async Task RegisteredReaderUsesCapturedOutfitAndRetainsSourceThroughCapture()
    {
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        var outfit = source.Add("outfits", "coat.gr2", bytes);
        var options = Options("./outfits/coat.gr2");
        var originalBytes = bytes.ToArray();
        source.OnOpened = reference =>
        {
            if (reference == body.Reference) { options[GrannyModelSourceOptions.BfbbOutfitSourceOption] = "./missing.gr2"; }
        };
        await using var owner = new ModelExportInputOwner(source);
        var callbackCount = 0;
        var result = await BfbbModelCapture.RunOwnedAsync(AssetBrowserCatalog.FromArchive(source), body.Reference,
            owner, options, async (prepared, token) =>
            {
                callbackCount++;
                token.ThrowIfCancellationRequested();
                var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
                Assert.Equal("awt.bfbb.appearance", scene.SourceFormat);
                Assert.Equal(2, prepared.Triangles);
                Assert.Equal(6, scene.Meshes.Sum(mesh => mesh.Primitives.Sum(primitive => primitive.Vertices.Count)));
                var originals = scene.NativeStates.Where(static state => state.Kind == "awt.granny.source").ToArray();
                Assert.Equal(2, originals.Length);
                var paths = new List<string?>();
                foreach (var state in originals)
                {
                    using var json = JsonDocument.Parse(state.PayloadJson);
                    paths.Add(json.RootElement.GetProperty("path").GetString());
                }
                Assert.Contains("models/body.gr2", paths);
                Assert.Contains("outfits/coat.gr2", paths);
                Assert.Single(scene.NativeStates, static state => state.Kind == "awt.bfbb.outfit-coverage");
                Assert.False(source.Disposed);
                Assert.Equal(0, source.ActiveStreams);
                await Task.Yield();
                Assert.False(source.Disposed);
                return 73;
            }, AmpleGate(), TestContext.Current.CancellationToken);

        Assert.Equal(73, result);
        Assert.Equal(1, callbackCount);
        Assert.Contains(body.Reference, source.Opened);
        Assert.Contains(outfit.Reference, source.Opened);
        Assert.Equal("./missing.gr2", options[GrannyModelSourceOptions.BfbbOutfitSourceOption]);
        Assert.Equal(originalBytes, bytes);
        Assert.True(source.Disposed);
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>Missing external clips and absent requested own clips fail rather than silently capturing the rest pose.</summary>
    /// <param name="ownAnimation">Whether to request the fixture's absent own clips instead of a missing external source.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnavailableAnimationCannotBecomeStaticCapture(bool ownAnimation)
    {
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        var outfit = source.Add("outfits", "coat.gr2", bytes);
        var options = Options("./outfits/coat.gr2");
        if (ownAnimation) { options.Add(GrannyModelSourceOptions.OwnAnimationOption, "true"); }
        else { options.Add(GrannyModelSourceOptions.AnimationSourceOption, "./clips/missing.gr2"); }
        await using var owner = new ModelExportInputOwner(source);
        var called = false;
        var outfitReads = new List<ArchiveBfbbPreviewStream>();
        source.WrapRead = (reference, input) =>
        {
            if (reference != outfit.Reference) return input;
            var tracked = new ArchiveBfbbPreviewStream(input, 0, null);
            outfitReads.Add(tracked);
            return tracked;
        };

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => BfbbModelCapture.RunOwnedAsync(
            AssetBrowserCatalog.FromArchive(source), body.Reference, owner, options,
            (_, _) => { called = true; return Task.FromResult(0); }, AmpleGate(), TestContext.Current.CancellationToken));

        Assert.Contains(ownAnimation ? "no supported animation clips" : "was not found in the retained source",
            failure.Message, StringComparison.Ordinal);
        Assert.False(called);
        if (ownAnimation)
        {
            var header = Assert.Single(outfitReads);
            Assert.Equal(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0x10, 4)), header.BytesRead);
            Assert.True(header.BytesRead < bytes.Length);
        }
        else Assert.Empty(outfitReads);
        Assert.True(source.Disposed);
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>A renderer failure remains the same failure after all ordinary input owners retire.</summary>
    [Fact]
    public async Task CaptureFailurePreservesIdentityAndRetiresInputs()
    {
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        source.Add("outfits", "coat.gr2", bytes);
        await using var owner = new ModelExportInputOwner(source);
        var failure = new IOException("capture output failed");

        var actual = await Assert.ThrowsAsync<IOException>(() => BfbbModelCapture.RunOwnedAsync(
            AssetBrowserCatalog.FromArchive(source), body.Reference, owner, Options("./outfits/coat.gr2"),
            (_, _) => throw failure, AmpleGate(), TestContext.Current.CancellationToken));

        Assert.Same(failure, actual);
        Assert.True(source.Disposed);
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>The actual native execution bridge transfers typed retirement only when its caller can retain the owner.</summary>
    /// <param name="retainInputFailures">Whether the prepared-source caller must receive the unfinished owner.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeExecutionBridgePreservesRetirementTransferAndLegacyReporting(bool retainInputFailures)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var releases = 0;
        var calls = 0;
        var retainedOwner = new ArchiveImagePreviewTestOwner(() => releases++);
        var cleanupFailure = new IOException("native owner remains unfinished");
        var marker = new ModelSourceRetirementException("native retirement failed", retainedOwner, cleanupFailure);
        int? exitCode = null;
        try
        {
            var observed = Record.Exception(() =>
            {
                exitCode = CaptureCommand.ExecuteNativeCapture(() =>
                {
                    calls++;
                    throw marker;
                }, "capture.png", output, error, retainInputFailures);
            });

            Assert.Equal(1, calls);
            Assert.Equal(0, releases);
            Assert.Empty(output.ToString());
            Assert.Same(retainedOwner, marker.RetainedInputOwner);
            Assert.Same(cleanupFailure, marker.InnerException);
            if (retainInputFailures)
            {
                Assert.Same(marker, observed);
                Assert.Null(exitCode);
                Assert.Empty(error.ToString());
            }
            else
            {
                Assert.Null(observed);
                Assert.Equal(1, exitCode);
                Assert.StartsWith("Capture failed: ", error.ToString());
                Assert.Contains("native retirement failed", error.ToString(), StringComparison.Ordinal);
                Assert.Contains("native owner remains unfinished", error.ToString(), StringComparison.Ordinal);
            }
        }
        finally
        {
            await marker.RetainedInputOwner.DisposeAsync();
        }
        Assert.Equal(1, releases);
    }

    /// <summary>An unfinished renderer remains ahead of the source until an explicit retry succeeds, without duplicate release.</summary>
    [Fact]
    public async Task FailedRenderRetirementKeepsSourceUntilOrderedRetry()
    {
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        source.Add("outfits", "coat.gr2", bytes);
        var cleanupFailure = new IOException("renderer is not retired");
        var renderingFailure = new IOException("original rendering failed");
        var attempts = 0;
        var renderReleases = 0;
        var sourceReleases = 0;
        var renderOwner = new ArchiveImagePreviewTestOwner(() =>
        {
            Assert.False(source.Disposed);
            attempts++;
            if (attempts <= 2) { throw cleanupFailure; }
            renderReleases++;
        });
        await using var owner = new ModelExportInputOwner(source,
            new ArchiveImagePreviewTestOwner(() => sourceReleases++));
        var original = new ModelSourceRetirementException("native capture retirement failed", renderOwner,
            cleanupFailure, renderingFailure);
        var originalCause = original.InnerException;

        var failure = await Assert.ThrowsAsync<ModelSourceRetirementException>(() => BfbbModelCapture.RunOwnedAsync(
            AssetBrowserCatalog.FromArchive(source), body.Reference, owner, Options("./outfits/coat.gr2"),
            async (_, _) =>
            {
                Assert.Same(cleanupFailure, await Assert.ThrowsAsync<IOException>(() => renderOwner.DisposeAsync().AsTask()));
                throw original;
            }, AmpleGate(), TestContext.Current.CancellationToken));

        Assert.Same(owner, failure.RetainedInputOwner);
        Assert.Collection(Assert.IsType<AggregateException>(failure.InnerException).InnerExceptions,
            value => Assert.Same(original, value), value => Assert.Same(cleanupFailure, value));
        Assert.Collection(Assert.IsType<AggregateException>(originalCause).InnerExceptions,
            value => Assert.Same(renderingFailure, value), value => Assert.Same(cleanupFailure, value));
        Assert.Equal(2, attempts);
        Assert.Equal(0, renderReleases);
        Assert.Equal(0, sourceReleases);
        Assert.False(source.Disposed);
        Assert.Equal(0, source.ActiveStreams);

        await failure.RetainedInputOwner.DisposeAsync();
        await failure.RetainedInputOwner.DisposeAsync();

        Assert.True(source.Disposed);
        Assert.Equal(3, attempts);
        Assert.Equal(1, renderReleases);
        Assert.Equal(1, sourceReleases);
        Assert.Same(originalCause, original.InnerException);
    }

    /// <summary>Cancellation inside the real prepared capture continuation cannot publish success or leak its source.</summary>
    [Fact]
    public async Task CaptureCancellationPreservesTokenAndRetiresInputs()
    {
        await using var source = new ArchiveModelTestSource();
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var body = source.Add("models", "body.gr2", bytes);
        source.Add("outfits", "coat.gr2", bytes);
        await using var owner = new ModelExportInputOwner(source);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var called = false;

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BfbbModelCapture.RunOwnedAsync(
            AssetBrowserCatalog.FromArchive(source), body.Reference, owner, Options("./outfits/coat.gr2"),
            (_, token) =>
            {
                called = true;
                Assert.Equal(cancellation.Token, token);
                Assert.False(source.Disposed);
                cancellation.Cancel();
                return Task.FromResult(0);
            }, AmpleGate(), cancellation.Token));

        Assert.True(called);
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.True(source.Disposed);
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>Pre-cancellation performs no payload read and still honors the transferred original source ownership.</summary>
    [Fact]
    public async Task PreCanceledCaptureReadsNothingAndRetiresTransferredSource()
    {
        await using var source = new ArchiveModelTestSource();
        var body = source.Add("models", "body.gr2", BfbbOutfitModelSourceTests.ModelBytes());
        await using var owner = new ModelExportInputOwner(source);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var called = false;

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BfbbModelCapture.RunOwnedAsync(
            AssetBrowserCatalog.FromArchive(source), body.Reference, owner, Options("./outfits/coat.gr2"),
            (_, _) => { called = true; return Task.FromResult(0); }, AmpleGate(), cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.False(called);
        Assert.Empty(source.Opened);
        Assert.True(source.Disposed);
    }

    /// <summary>Provides the actual production option key without creating a replacement input or decoder.</summary>
    private static Dictionary<string, string> Options(string path) =>
        new() { [GrannyModelSourceOptions.BfbbOutfitSourceOption] = path };

    /// <summary>Supplies deterministic existing admission without observing host memory.</summary>
    private static ModelMemoryGate AmpleGate() => new(static () => new ModelMemorySample(64L * 1024 * 1024 * 1024));

    /// <summary>Uses an actual portable native-state value without creating a native renderer.</summary>
    private static SceneCaptureState State() => new(0, 320, 200,
        new CameraPose(new Vector3(1, 2, 3), Vector3.UnitZ, new Vector3(1, 1, 0)),
        CameraLens.Orthographic(8, 0.25f, 300), new Vector3(0.1f), Vector3.UnitY, Vector3.One,
        0.5f, true, 0, 0.75f, 7.25);

    /// <summary>Finds the actual command-owned typed option by its public spelling.</summary>
    private static Option<T> Option<T>(Command command, string name) =>
        command.Options.OfType<Option<T>>().Single(option => option.Name == name || option.Aliases.Contains(name));
}
