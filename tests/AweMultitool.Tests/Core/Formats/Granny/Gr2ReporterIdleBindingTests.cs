using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks the measured reporter idle independently of the existing Biologist profile.</summary>
/// <param name="paths">The established optional private-corpus locator, used only by the explicit corpus test.</param>
public sealed class Gr2ReporterIdleBindingTests(TestPaths paths)
{
    private const string Model = "Models/NewsReporter/reporter_model.GR2";
    private const string Scene = "scenes/L3C_jellyCon/JC_report.sb5";
    private const string Clip = "reporter_idle1.GR2";
    private const string Profile = "lcp-newsreporter-default-idle1-v1";
    private const string Digest = "c2c0d2c87ac55971c60a2741f83cabd7336c3737b512f651377d2a9aaa4d6742";

    /// <summary>Source-local evidence and the idle remain within the exact selected installation prefix.</summary>
    /// <param name="selected">The original source-relative model path.</param>
    /// <param name="prefix">The normalized installation prefix expected in every resolved companion.</param>
    [Theory]
    [InlineData("Models/NewsReporter/reporter_model.GR2", "")]
    [InlineData("game/Models/NewsReporter/reporter_model.GR2", "game/")]
    [InlineData("disc\\game\\Models\\NewsReporter\\reporter_model.GR2", "disc/game/")]
    public void SourceEvidenceAndClipStayWithinSelectedInstallation(string selected, string prefix)
    {
        Assert.True(Gr2ModelIdleBinding.TryGetSourceEvidence(selected, out var executable, out var scenePath));
        Assert.Equal(prefix + "sb_lcp.exe", executable);
        Assert.Equal(prefix + Scene, scenePath);
        using var scene = Document(Chain());
        var binding = Gr2ModelIdleBinding.MatchSource(selected, Convert.FromHexString(Digest), scene,
            TestContext.Current.CancellationToken);
        Assert.NotNull(binding);
        Assert.Equal(prefix + "Models/NewsReporter/" + Clip, binding.AnimationPath);
        Assert.Equal(Profile, binding.OwnerIdentity);
        Assert.Equal(Digest, binding.ExecutableSha256);
    }

    /// <summary>The physical path and authored case variants select reporter provenance, without reusing Biologist identity.</summary>
    [Fact]
    public void PhysicalBindingUsesReporterSiblingAndProvenance()
    {
        using var scene = Document(Chain(name: "models\\NEWSREPORTER\\REPORTER_MODEL.gr2"),
            selfPath: "SCENES\\l3c_JELLYCON\\jc_REPORT.SB5");
        var model = Physical(Model);
        var binding = Gr2ModelIdleBinding.Match(model, Convert.FromHexString(Digest), scene,
            TestContext.Current.CancellationToken);
        Assert.NotNull(binding);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(model)!, Clip), binding.AnimationPath);
        Assert.Equal(Profile, binding.OwnerIdentity);
        Assert.NotEqual(Gr2ModelIdleBinding.Profile, binding.OwnerIdentity);
        Assert.Equal(Digest, binding.ExecutableSha256);
        Assert.Null(Gr2ModelIdleBinding.Match(Physical("Models/biologist/biologist_model.GR2"),
            Convert.FromHexString(Digest), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Traversal, absolute catalog paths, partial directory suffixes and other files do not inherit reporter evidence.</summary>
    /// <param name="selected">An unsafe or unrelated source-relative model identity.</param>
    [Theory]
    [InlineData("/Models/NewsReporter/reporter_model.GR2")]
    [InlineData("game/../Models/NewsReporter/reporter_model.GR2")]
    [InlineData("game//Models/NewsReporter/reporter_model.GR2")]
    [InlineData("OtherModels/NewsReporter/reporter_model.GR2")]
    [InlineData("Models/NewsReporter/nested/reporter_model.GR2")]
    [InlineData("Models/NewsReporter/reporter_idle1.GR2")]
    public void NoncanonicalOrUnmeasuredSourcePathsAreRejected(string selected)
    {
        Assert.False(Gr2ModelIdleBinding.TryGetSourceEvidence(selected, out var executable, out var scenePath));
        Assert.Empty(executable);
        Assert.Empty(scenePath);
        using var scene = Document(Chain());
        Assert.Null(Gr2ModelIdleBinding.MatchSource(selected, Convert.FromHexString(Digest), scene,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Another executable revision or incomplete hash cannot authorize a default clip.</summary>
    [Fact]
    public void ExecutableRevisionMustMatchCompletely()
    {
        using var scene = Document(Chain());
        var wrong = Convert.FromHexString(Digest);
        wrong[^1] ^= 1;
        var token = TestContext.Current.CancellationToken;
        Assert.Null(Gr2ModelIdleBinding.Match(Physical(Model), wrong, scene, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(Model, wrong, scene, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(Model, new byte[31], scene, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(Model, [], scene, token));
    }

    /// <summary>The reporter owner in a different scene or under an unrelated authored model name is insufficient.</summary>
    [Fact]
    public void SceneAndAuthoredModelMustBothMatchReporter()
    {
        var token = TestContext.Current.CancellationToken;
        var digest = Convert.FromHexString(Digest);
        using var biologistScene = Document(Chain(), "scenes/L3D_jellyfields/JF_prof.sb5");
        using var otherScene = Document(Chain(), "scenes/L3C_jellyCon/JC_other.sb5");
        using var traversalScene = Document(Chain(), "../" + Scene);
        using var unrelated = Document(Chain(name: "Models/Other/reporter_model.GR2"));
        using var traversalModel = Document(Chain(name: "../" + Model));
        using var reporter = Document(Chain());
        Assert.Null(Gr2ModelIdleBinding.MatchSource(Model, digest, biologistScene, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(Model, digest, otherScene, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(Model, digest, traversalScene, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(Model, digest, unrelated, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(Model, digest, traversalModel, token));
        Assert.Null(Gr2ModelIdleBinding.Match(Physical("Models/Other/reporter_model.GR2"), digest,
            reporter, token));
    }

    /// <summary>Repeated occurrences remain ambiguous, even if their default clip or their owner class agrees.</summary>
    /// <param name="secondOwner">The class of the second matching occurrence.</param>
    [Theory]
    [InlineData("NPCX")]
    [InlineData("DOOR")]
    public void RepeatedReporterNamesAreAmbiguous(string secondOwner)
    {
        using var scene = Document([.. Chain(), .. Chain(ownerCode: secondOwner)]);
        Assert.Null(Gr2ModelIdleBinding.MatchSource(Model, Convert.FromHexString(Digest), scene,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Other actors do not introduce ambiguity or substitute for the reporter's own complete declaration.</summary>
    [Fact]
    public void UnrelatedNpcDoesNotOverrideReporterEvidence()
    {
        using var scene = Document([.. Chain(name: "Models/biologist/biologist_model.GR2"), .. Chain()]);
        var binding = Gr2ModelIdleBinding.MatchSource(Model, Convert.FromHexString(Digest), scene,
            TestContext.Current.CancellationToken);
        Assert.NotNull(binding);
        Assert.Equal(Profile, binding.OwnerIdentity);
    }

    /// <summary>NPC layout changes, animation override lists and interrupted inheritance chains decline the engine-default binding.</summary>
    /// <param name="defect">The changed authored owner or animation chain.</param>
    [Theory]
    [InlineData("npc-revision")]
    [InlineData("owner-class")]
    [InlineData("animation-overrides")]
    [InlineData("animation-extent")]
    [InlineData("missing-walk")]
    [InlineData("separated-animation")]
    public void ChangedOrOverriddenChainCannotClaimEngineDefault(string defect)
    {
        var chain = Chain();
        switch (defect)
        {
            case "npc-revision": chain[0] = Record("NPCX", 42, 1432, Model); break;
            case "owner-class": chain[0] = Record("PCXX", 43, 1432, Model); break;
            case "animation-overrides": chain[2] = Record("ANIM", 9, 290); break;
            case "animation-extent": chain[2] = Record("ANIM", 8, 33); break;
            case "missing-walk": chain = [chain[0], chain[1], chain[2], chain[4]]; break;
            case "separated-animation": chain = [chain[0], chain[1], Record("CAMR", 1, 32), chain[2], chain[3], chain[4]]; break;
        }
        using var scene = Document(chain);
        var digest = Convert.FromHexString(Digest);
        Assert.Null(Gr2ModelIdleBinding.Match(Physical(Model), digest, scene, TestContext.Current.CancellationToken));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(Model, digest, scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Neither physical nor retained-source admission returns a binding after cancellation.</summary>
    [Fact]
    public void CanceledAdmissionDoesNotPublishReporterIdle()
    {
        using var scene = Document(Chain());
        var canceled = new CancellationToken(canceled: true);
        Assert.Throws<OperationCanceledException>(() => Gr2ModelIdleBinding.Match(Physical(Model),
            Convert.FromHexString(Digest), scene, canceled));
        Assert.Throws<OperationCanceledException>(() => Gr2ModelIdleBinding.MatchSource(Model,
            Convert.FromHexString(Digest), scene, canceled));
    }

    /// <summary>The staged executable and parsed scene authorize a real readable reporter animation, without editing private inputs.</summary>
    [CorpusFact]
    public async Task MeasuredCorpusSceneAndExecutableResolveReadableReporterClip()
    {
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "The measured LCP installation is not staged.");
        var modelPath = build.File(Model);
        var scenePath = build.File(Scene);
        var executablePath = build.File("sb_lcp.exe");
        var clipPath = build.File("Models/NewsReporter/" + Clip);
        Assert.SkipUnless(modelPath is not null && scenePath is not null && executablePath is not null && clipPath is not null,
            "The reporter model, idle clip, authored scene or executable is not staged.");
        Assert.Equal(860_160L, new FileInfo(executablePath).Length);
        var token = TestContext.Current.CancellationToken;
        var digest = SHA256.HashData(await File.ReadAllBytesAsync(executablePath, token));
        Assert.Equal(Digest, Convert.ToHexString(digest).ToLowerInvariant());
        using var scene = SceneFile.Parse(await File.ReadAllBytesAsync(scenePath, token), scenePath, token);
        Assert.True(scene.IsComplete);
        var physical = Gr2ModelIdleBinding.Match(modelPath, digest, scene, token);
        var source = Gr2ModelIdleBinding.MatchSource(Model, digest, scene, token);
        var located = Gr2ModelIdleBinding.Find(modelPath, cancellationToken: token);
        Assert.NotNull(physical);
        Assert.NotNull(source);
        Assert.NotNull(located);
        Assert.Equal(Profile, physical.OwnerIdentity);
        Assert.Equal(Profile, source.OwnerIdentity);
        Assert.Equal(physical.AnimationPath, located.AnimationPath);
        Assert.Equal(physical.OwnerIdentity, located.OwnerIdentity);
        Assert.Equal(physical.ExecutableSha256, located.ExecutableSha256);
        Assert.Equal(physical.ExecutableSha256, source.ExecutableSha256);
        Assert.Equal(Path.GetFullPath(clipPath), physical.AnimationPath, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Models/NewsReporter/" + Clip, source.AnimationPath);
        var clipBytes = await File.ReadAllBytesAsync(clipPath, token);
        var tree = Gr2TypeTree.Parse(Gr2Container.Parse(clipBytes, Clip));
        var clip = Assert.Single(Gr2AnimationReader.Read(tree));
        token.ThrowIfCancellationRequested();
        Assert.True(clip.Duration > 0);
        Assert.Contains(clip.TrackGroups, group => group.TransformTracks.Count > 0);
    }

    /// <summary>Creates the measured reporter inheritance chain without opening any corpus files.</summary>
    /// <param name="ownerCode">The root engine class.</param>
    /// <param name="name">The authored source-relative model name.</param>
    /// <returns>Owner, model, default-animation, walk and idle records in authored order.</returns>
    private static SceneRecord[] Chain(string ownerCode = "NPCX", string name = Model) =>
    [
        Record(ownerCode, 43, 1432, name), Record("MODL", 3, 16), Record("ANIM", 8, 32),
        Record("WALK", 0, 6), Record("IDLE", 0, 34)
    ];

    /// <summary>Materializes an independent tagged scene record with its inline model identity.</summary>
    /// <param name="code">The four-character engine code.</param><param name="version">The stored revision or count.</param>
    /// <param name="length">The complete record extent.</param><param name="name">The optional inline source path.</param>
    /// <returns>A record retaining all supplied bytes.</returns>
    private static SceneRecord Record(string code, int version, int length, string name = "")
    {
        var bytes = new byte[length];
        Encoding.ASCII.GetBytes(new string(code.Reverse().ToArray())).CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), checked((ushort)version));
        Encoding.ASCII.GetBytes(name).CopyTo(bytes, 6);
        return new SceneRecord { Code = code, Version = version, Offset = 0, Length = length, ExtraBlocks = 0, Data = bytes };
    }

    /// <summary>Wraps records in complete generation-three framing and the supplied authored scene identity.</summary>
    /// <param name="records">The ordered record chain.</param><param name="selfPath">The source's own scene path.</param>
    /// <returns>A disposable scene independent of private corpus access.</returns>
    private static SceneDocument Document(IReadOnlyList<SceneRecord> records, string selfPath = Scene)
    {
        var length = records.Sum(record => record.Length) + 4;
        return new SceneDocument
        {
            Name = "reporter-idle.sb5",
            SelfPath = selfPath,
            Generation = SceneGeneration.Generation3,
            Records = records,
            HasTerminator = true,
            Length = length,
            BytesConsumed = length
        };
    }

    /// <summary>Builds a synthetic full installation path without creating or reading files.</summary>
    /// <param name="relative">The installation-relative path.</param><returns>The absolute synthetic source path.</returns>
    private static string Physical(string relative)
        => Path.Combine(Path.GetTempPath(), "awt-reporter-idle-evidence", relative.Replace('/', Path.DirectorySeparatorChar));
}
