using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks that Granny 2 idle admission requires the measured source, executable and authored NPC scene evidence.</summary>
public sealed class Gr2ModelIdleBindingTests
{
    private const string VerifiedDigest = "c2c0d2c87ac55971c60a2741f83cabd7336c3737b512f651377d2a9aaa4d6742";
    private const string ScenePath = "scenes/L3D_jellyfields/JF_prof.sb5";
    private const string ModelName = "Models\\biologist\\biologist_model.GR2";
    private const string BfbbDigest = "78090f8c9a5408e40a12c5d9256c12688e2c6fd25b42bf4cc9e1e5d116628a07";
    private const string BfbbModelDigest = "27fccfd74e8c26097cf6c3b9a87bc06108760a1de6f9c3ddfe47823b99b3bf65";
    private const string BfbbModelPath = "Models/People/sb/SB_Model.GR2";
    private const string MovieDigest = "06f87c472db173f988f634958db053f5651b8e0b79c6380810f21dd5c13faf3c";
    private const string MovieSpongeBobModelDigest = "df7790c722a5564094f6f227b92deb9efc77eed729ee46b8c5ed0ae71d032d07";
    private const string MoviePatrickModelDigest = "823dcd40c36b1eddabc366e21b4a5a25c3a3376f46705c4891b0455a73320c58";

    /// <summary>The Movie executable alone selects each character's idle and the item its set-up code attaches.</summary>
    /// <param name="model">The catalog occurrence.</param><param name="prefix">Its installation prefix.</param>
    /// <param name="identity">The expected profile.</param><param name="idle">The expected idle beside the model.</param>
    /// <param name="item">The expected worn item under the installation's Items folder.</param>
    [Theory]
    [InlineData("Models/sb/sb_model.GR2", "", Gr2ModelIdleBinding.MovieSpongeBobProfile,
        "Models/sb/sb_idle1.GR2", "Items/Chapter3/clothesb_model.GR2")]
    [InlineData("disc/DATA1/models/SB/SB_MODEL.gr2", "disc/DATA1/", Gr2ModelIdleBinding.MovieSpongeBobProfile,
        "disc/DATA1/models/SB/sb_idle1.GR2", "disc/DATA1/Items/Chapter3/clothesb_model.GR2")]
    [InlineData("game/Models/patrick/patrick_model.gr2", "game/", Gr2ModelIdleBinding.MoviePatrickProfile,
        "game/Models/patrick/patrick_idle1.GR2", "game/Items/Chapter1/patpantsb_model.gr2")]
    public void MovieActorsBindIdleAndWornItemFromTheExecutableAlone(string model, string prefix, string identity,
        string idle, string item)
    {
        var token = TestContext.Current.CancellationToken;
        Assert.True(Gr2ModelIdleBinding.TryGetSourceEvidence(model, out var executable, out var scenePath, out var profile));
        Assert.Equal(prefix + "sb4.exe", executable);
        Assert.Equal(string.Empty, scenePath);
        Assert.Null(profile.ScenePath);
        Assert.True(profile.HasInitialAppearance);
        Assert.True(Gr2ModelIdleBinding.IsInitialAppearanceCandidate(model));

        var binding = Assert.IsType<ModelIdleBinding>(Gr2ModelIdleBinding.MatchSource(model,
            Convert.FromHexString(MovieDigest), null, token));
        Assert.Equal(identity, binding.OwnerIdentity);
        Assert.Equal(idle, binding.AnimationPath);
        Assert.Equal(item, binding.InitialOutfitPath);
        Assert.Equal(MovieDigest, binding.ExecutableSha256, ignoreCase: true);
        Assert.True(Gr2ModelIdleBinding.OwnsInitialAppearance(binding));
    }

    /// <summary>Another executable, a declaration from another profile, or another body never dresses a Movie character.</summary>
    [Fact]
    public void MovieActorsRequireTheirOwnExecutableBodyAndNoBorrowedDeclaration()
    {
        var token = TestContext.Current.CancellationToken;
        const string model = "Models/sb/sb_model.GR2";
        using var declaration = BfbbDocument([Record("BBPL", 18, 114, "sb")]);
        Assert.Null(Gr2ModelIdleBinding.MatchSource(model, Convert.FromHexString(BfbbDigest), null, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(model, Convert.FromHexString(VerifiedDigest), null, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(model, [], null, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(model, Convert.FromHexString(MovieDigest), declaration, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource("Models/sponge/sb_model.GR2", Convert.FromHexString(MovieDigest), null, token));
        // A profile that needs a declaration is not satisfied by its executable alone.
        Assert.Null(Gr2ModelIdleBinding.MatchSource(BfbbModelPath, Convert.FromHexString(BfbbDigest), null, token));
        Assert.False(Gr2ModelIdleBinding.IsInitialAppearanceCandidate("Models/biologist/biologist_model.GR2"));
        Assert.False(Gr2ModelIdleBinding.IsInitialAppearanceCandidate("Models/Sponge/Sponge_model.GR2"));

        var binding = Assert.IsType<ModelIdleBinding>(Gr2ModelIdleBinding.MatchSource(model,
            Convert.FromHexString(MovieDigest), null, token));
        Assert.True(Gr2ModelIdleBinding.AdmitsSourceModel(binding, MovieBody(MovieSpongeBobModelDigest), token));
        Assert.False(Gr2ModelIdleBinding.AdmitsSourceModel(binding, MovieBody(MoviePatrickModelDigest), token));
        Assert.False(Gr2ModelIdleBinding.AdmitsSourceModel(binding, MovieBody(BfbbModelDigest), token));
        Assert.False(Gr2ModelIdleBinding.AdmitsSourceModel(binding, MovieBody(null), token));
        Assert.False(Gr2ModelIdleBinding.OwnsInitialAppearance(binding with { OwnerIdentity = "unknown-profile" }));
        Assert.False(Gr2ModelIdleBinding.OwnsInitialAppearance(binding with { OwnerIdentity = Gr2ModelIdleBinding.Profile }));
    }

    /// <summary>A physical selection keeps the idle beside the model and the item under the executable's folder.</summary>
    [Fact]
    public void MoviePhysicalBindingPlacesTheItemUnderTheInstallation()
    {
        var root = Path.Combine(Path.GetTempPath(), "awt-movie-item-evidence");
        var model = Path.Combine(root, "Models", "patrick", "patrick_model.gr2");
        var binding = Assert.IsType<ModelIdleBinding>(Gr2ModelIdleBinding.Match(model,
            Convert.FromHexString(MovieDigest), null, TestContext.Current.CancellationToken));
        Assert.Equal(Path.Combine(root, "Models", "patrick", "patrick_idle1.GR2"), binding.AnimationPath);
        Assert.Equal(Path.Combine(root, "Items", "Chapter1", "patpantsb_model.gr2"), binding.InitialOutfitPath);
        Assert.Equal(Gr2ModelIdleBinding.MoviePatrickProfile, binding.OwnerIdentity);
    }

    /// <summary>Creates a minimal identified body whose only qualifying evidence is its consumed digest.</summary>
    private static ModelDocument MovieBody(string? digest) =>
        new("awt.gr2", "body", [new SceneDefinition("scene", [0])], [new SceneNode("root", Matrix4x4.Identity)], [])
        { SourceProvenance = digest is null ? null : new SceneSourceProvenance("Models/sb/sb_model.GR2", digest) };

    /// <summary>The measured BFBB player keeps its engine, scene and initial idle in the same retained installation.</summary>
    /// <param name="model">The original catalog occurrence.</param><param name="prefix">Its installation prefix.</param>
    [Theory]
    [InlineData(BfbbModelPath, "")]
    [InlineData("game/Models/People/sb/SB_Model.GR2", "game/")]
    [InlineData("archive\\game\\models\\people\\SB\\sb_model.gr2", "archive/game/")]
    public void BfbbSourceEvidenceRetainsInstallationPrefix(string model, string prefix)
    {
        Assert.True(Gr2ModelIdleBinding.TryGetSourceEvidence(model, out var executable, out var scenePath, out var profile));
        Assert.Equal(prefix + "sb3.exe", executable);
        Assert.Equal(prefix + "Scenes/bbmga01.scn3", scenePath);
        Assert.Equal(659_456, profile.ExecutableLength);
        Assert.Equal(BfbbDigest, profile.ExecutableSha256);
        Assert.Equal(BfbbModelDigest, profile.ModelSha256);
        using var scene = BfbbDocument([Record("BBPL", 18, 114, "sb")]);
        var binding = Assert.IsType<ModelIdleBinding>(Gr2ModelIdleBinding.MatchSource(model,
            Convert.FromHexString(BfbbDigest), scene, TestContext.Current.CancellationToken));
        Assert.Equal(prefix + "Models/People/sb/SB_Idle1.GR2", binding.AnimationPath, ignoreCase: true);
        Assert.Equal("bfbb-bbpl-sb-initial-idle1-v1", binding.OwnerIdentity);
        Assert.Equal(BfbbDigest, binding.ExecutableSha256);
        var physical = Path.Combine(Path.GetTempPath(), "awt-bfbb-idle-evidence", BfbbModelPath.Replace('/', Path.DirectorySeparatorChar));
        var physicalBinding = Assert.IsType<ModelIdleBinding>(Gr2ModelIdleBinding.Match(physical,
            Convert.FromHexString(BfbbDigest), scene, TestContext.Current.CancellationToken));
        Assert.Equal(Path.Combine(Path.GetDirectoryName(physical)!, "SB_Idle1.GR2"), physicalBinding.AnimationPath);
        Assert.Equal(binding.OwnerIdentity, physicalBinding.OwnerIdentity);
    }

    /// <summary>Another executable or a partial digest cannot establish the BFBB activation rule.</summary>
    [Fact]
    public void BfbbOtherExecutableRevisionsAreRejected()
    {
        using var scene = BfbbDocument([Record("BBPL", 18, 114, "sb")]);
        var changed = Convert.FromHexString(BfbbDigest);
        changed[^1] ^= 1;
        foreach (var digest in new[] { changed, Convert.FromHexString(VerifiedDigest), Array.Empty<byte>(), new byte[31] })
            Assert.Null(Gr2ModelIdleBinding.MatchSource(BfbbModelPath, digest, scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Player filenames, neighboring models and unsafe source aliases do not establish the measured occurrence.</summary>
    /// <param name="model">An unqualified selected source path.</param>
    [Theory]
    [InlineData("Models/People/sb/SB_Idle1.GR2")]
    [InlineData("Models/People/other/SB_Model.GR2")]
    [InlineData("OtherModels/People/sb/SB_Model.GR2")]
    [InlineData("game/../Models/People/sb/SB_Model.GR2")]
    [InlineData("/Models/People/sb/SB_Model.GR2")]
    public void BfbbOtherSelectedOccurrencesAreRejected(string model)
    {
        Assert.False(Gr2ModelIdleBinding.TryGetSourceEvidence(model, out _, out _));
        using var scene = BfbbDocument([Record("BBPL", 18, 114, "sb")]);
        Assert.Null(Gr2ModelIdleBinding.MatchSource(model, Convert.FromHexString(BfbbDigest), scene,
            TestContext.Current.CancellationToken));
    }

    /// <summary>The initial idle applies only to the complete BBPL18 player declaration measured in the original scene.</summary>
    /// <param name="code">Owner class.</param><param name="version">Serializer revision.</param>
    /// <param name="length">Original record extent.</param><param name="name">Authored player name.</param>
    [Theory]
    [InlineData("BBPL", 17, 114, "sb")]
    [InlineData("BBPL", 19, 114, "sb")]
    [InlineData("BBPL", 18, 113, "sb")]
    [InlineData("BBPL", 18, 115, "sb")]
    [InlineData("NPCX", 18, 114, "sb")]
    [InlineData("DOOR", 18, 114, "sb")]
    [InlineData("BBPL", 18, 114, "other")]
    public void BfbbChangedPlayerLayoutIsRejected(string code, int version, int length, string name)
    {
        using var scene = BfbbDocument([Record(code, version, length, name)]);
        Assert.Null(Gr2ModelIdleBinding.MatchSource(BfbbModelPath, Convert.FromHexString(BfbbDigest), scene,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Additional payload blocks cannot reuse the qualified fixed-size player layout.</summary>
    [Fact]
    public void BfbbPlayerExtraBlocksAreRejected()
    {
        using var scene = BfbbDocument([Record("BBPL", 18, 114, "sb", extraBlocks: 1)]);
        Assert.Null(Gr2ModelIdleBinding.MatchSource(BfbbModelPath, Convert.FromHexString(BfbbDigest), scene,
            TestContext.Current.CancellationToken));
    }

    /// <summary>A second matching name is ambiguous even when its class or revision differs.</summary>
    /// <param name="code">Second owner class.</param><param name="version">Second owner revision.</param>
    [Theory]
    [InlineData("BBPL", 18)]
    [InlineData("BBPL", 17)]
    [InlineData("DOOR", 18)]
    public void BfbbDuplicatePlayerDeclarationsAreRejected(string code, int version)
    {
        using var scene = BfbbDocument([Record("BBPL", 18, 114, "sb"), Record(code, version, 114, "sb")]);
        Assert.Null(Gr2ModelIdleBinding.MatchSource(BfbbModelPath, Convert.FromHexString(BfbbDigest), scene,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Generation 2 needs complete byte consumption, but has neither a self path nor a DONE terminator.</summary>
    [Fact]
    public void BfbbSceneCompletenessAndGenerationAreRequired()
    {
        var player = Record("BBPL", 18, 114, "sb");
        using var complete = BfbbDocument([Record("BBPL", 18, 114, "other"), player]);
        using var partial = BfbbDocument([player], completeBytes: false);
        using var wrongGeneration = Document([player], selfPath: "Scenes/bbmga01.scn3");
        using var absent = BfbbDocument([]);
        var digest = Convert.FromHexString(BfbbDigest);
        var token = TestContext.Current.CancellationToken;
        Assert.True(complete.IsComplete);
        Assert.False(complete.HasTerminator);
        Assert.NotNull(Gr2ModelIdleBinding.MatchSource(BfbbModelPath, digest, complete, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(BfbbModelPath, digest, partial, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(BfbbModelPath, digest, wrongGeneration, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(BfbbModelPath, digest, absent, token));
        Assert.Throws<OperationCanceledException>(() => Gr2ModelIdleBinding.MatchSource(BfbbModelPath,
            Convert.FromHexString(BfbbDigest), complete, new CancellationToken(true)));
    }

    /// <summary>The qualified initial pose uses exact model provenance without inventing an anatomy crop.</summary>
    /// <param name="digest">Already-read source identity.</param><param name="format">Decoded model family.</param>
    /// <param name="clipCount">Number of retained clips.</param><param name="admitted">Expected exact-profile admission.</param>
    [Theory]
    [InlineData(BfbbModelDigest, "Granny2", 1, true)]
    [InlineData(BfbbModelDigest, "awt.gr2", 1, true)]
    [InlineData(null, "awt.gr2", 1, false)]
    [InlineData("27fccfd74e8c26097cf6c3b9a87bc06108760a1de6f9c3ddfe47823b99b3bf64", "awt.gr2", 1, false)]
    [InlineData(BfbbModelDigest, "other", 1, false)]
    [InlineData(BfbbModelDigest, "awt.gr2", 0, false)]
    [InlineData(BfbbModelDigest, "awt.gr2", 2, false)]
    public void BfbbPreparedIdleRequiresExactModelRevision(string? digest, string format, int clipCount, bool admitted)
    {
        using var declaration = BfbbDocument([Record("BBPL", 18, 114, "sb")]);
        var token = TestContext.Current.CancellationToken;
        var binding = Assert.IsType<ModelIdleBinding>(Gr2ModelIdleBinding.MatchSource(BfbbModelPath,
            Convert.FromHexString(BfbbDigest), declaration, token));
        var scene = new ModelDocument(format, "unqualified anatomy", [new SceneDefinition("scene", [0])],
            [new SceneNode("root", Matrix4x4.Identity)], [], animations:
            Enumerable.Range(0, clipCount).Select(_ => new SceneAnimation("idle", [],
                transformTracks: [new(0, SceneTransformProperty.Translation, [0, 1], [0, 0, 0, 1, 0, 0])], durationSeconds: 1)))
        { SourceProvenance = digest is null ? null : new SceneSourceProvenance(BfbbModelPath, digest) };
        Assert.Equal(admitted, Gr2ModelIdleBinding.AdmitsPreparedModel(binding, scene, token));
        Assert.Equal(digest == BfbbModelDigest && format is "Granny2" or "awt.gr2",
            Gr2ModelIdleBinding.AdmitsSourceModel(binding, scene, token));
        Assert.Null(ModelPortraitBinding.TryCreate(scene, token));
        var unknown = binding with { OwnerIdentity = "unknown-profile" };
        Assert.False(Gr2ModelIdleBinding.AdmitsPreparedModel(unknown, scene, token));
        Assert.False(Gr2ModelIdleBinding.AdmitsSourceModel(unknown, scene, token));
        var wrongEngine = binding with { ExecutableSha256 = VerifiedDigest };
        Assert.False(Gr2ModelIdleBinding.AdmitsPreparedModel(wrongEngine, scene, token));
        Assert.False(Gr2ModelIdleBinding.AdmitsSourceModel(wrongEngine, scene, token));
    }

    /// <summary>The measured initial outfit uses only its NUL-bounded BBPL slot and preserves the model's installation prefix.</summary>
    /// <param name="padding">Bytes following the first NUL, which are not part of the authored outfit name.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(255)]
    public void BfbbInitialOutfitUsesBoundedFieldAndIgnoresPadding(int padding)
    {
        var field = Enumerable.Repeat((byte)padding, 32).ToArray();
        Encoding.ASCII.GetBytes("outfit1\0").CopyTo(field, 0);
        using var scene = BfbbDocument([Record("BBPL", 18, 114, "sb", outfitField: field)]);
        var token = TestContext.Current.CancellationToken;
        var digest = Convert.FromHexString(BfbbDigest);
        var relative = Assert.IsType<ModelIdleBinding>(Gr2ModelIdleBinding.MatchSource(
            "installation/" + BfbbModelPath, digest, scene, token));
        Assert.Equal("installation/Models/People/sb/outfit1_Model.GR2", relative.InitialOutfitPath);
        Assert.Equal("installation/Models/People/sb/SB_Idle1.GR2", relative.AnimationPath);
        Assert.Equal(Gr2ModelIdleBinding.BfbbProfile, relative.OwnerIdentity);

        var physicalPath = Path.Combine(Path.GetTempPath(), "awt-bfbb-outfit-evidence", BfbbModelPath.Replace('/', Path.DirectorySeparatorChar));
        var physical = Assert.IsType<ModelIdleBinding>(Gr2ModelIdleBinding.Match(physicalPath, digest, scene, token));
        Assert.Equal(Path.Combine(Path.GetDirectoryName(physicalPath)!, "outfit1_Model.GR2"), physical.InitialOutfitPath);
    }

    /// <summary>Missing, unbounded, unrelated and path-shaped field values preserve the qualified idle without inventing an outfit.</summary>
    /// <param name="name">Authored NUL-terminated name; null fills all 32 bytes without a terminator.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("outfit2")]
    [InlineData("outfit1_Model.GR2")]
    [InlineData("../outfit1")]
    [InlineData("outfit1x")]
    public void BfbbUnknownOrUnterminatedOutfitDoesNotGuess(string? name)
    {
        var field = Enumerable.Repeat((byte)'x', 32).ToArray();
        Encoding.ASCII.GetBytes(name is null ? "outfit1" : name + "\0").CopyTo(field, 0);
        using var scene = BfbbDocument([Record("BBPL", 18, 114, "sb", outfitField: field)]);
        var binding = Assert.IsType<ModelIdleBinding>(Gr2ModelIdleBinding.MatchSource(BfbbModelPath,
            Convert.FromHexString(BfbbDigest), scene, TestContext.Current.CancellationToken));
        Assert.Null(binding.InitialOutfitPath);
        Assert.Equal("Models/People/sb/SB_Idle1.GR2", binding.AnimationPath);
    }

    /// <summary>The outfit field alone cannot bypass the qualified engine, model path, complete scene or unique player layout.</summary>
    [Fact]
    public void BfbbOutfitCannotBypassSourceProfileAdmission()
    {
        var field = new byte[32];
        Encoding.ASCII.GetBytes("outfit1").CopyTo(field, 0);
        var player = Record("BBPL", 18, 114, "sb", outfitField: field);
        using var complete = BfbbDocument([player]);
        using var partial = BfbbDocument([player], completeBytes: false);
        using var duplicate = BfbbDocument([player, Record("BBPL", 18, 114, "sb", outfitField: field)]);
        using var wrongClass = BfbbDocument([Record("NPCX", 18, 114, "sb", outfitField: field)]);
        using var wrongRevision = BfbbDocument([Record("BBPL", 17, 114, "sb", outfitField: field)]);
        using var wrongGeneration = Document([player], selfPath: "Scenes/bbmga01.scn3");
        var digest = Convert.FromHexString(BfbbDigest);
        var token = TestContext.Current.CancellationToken;
        foreach (var scene in new[] { partial, duplicate, wrongClass, wrongRevision, wrongGeneration })
            Assert.Null(Gr2ModelIdleBinding.MatchSource(BfbbModelPath, digest, scene, token));
        Assert.Null(Gr2ModelIdleBinding.MatchSource("Models/People/other/SB_Model.GR2", digest, complete, token));
        digest[^1] ^= 1;
        Assert.Null(Gr2ModelIdleBinding.MatchSource(BfbbModelPath, digest, complete, token));
    }

    /// <summary>Creates a complete generation-2 declaration with no generation-3 framing.</summary>
    private static SceneDocument BfbbDocument(IReadOnlyList<SceneRecord> records, bool completeBytes = true) =>
        Document(records, selfPath: "", generation: SceneGeneration.Generation2, terminated: false, completeBytes: completeBytes);

    /// <summary>Source-relative admission keeps all measured evidence and the clip within the same catalog installation prefix.</summary>
    /// <param name="model">The measured model with an optional retained-source prefix.</param>
    /// <param name="prefix">The expected normalized installation prefix.</param>
    [Theory]
    [InlineData("Models/biologist/biologist_model.GR2", "")]
    [InlineData("game/Models/biologist/biologist_model.GR2", "game/")]
    [InlineData("archive\\game\\Models\\biologist\\biologist_model.GR2", "archive/game/")]
    public void SourceEvidenceAndIdleRetainTheInstallationPrefix(string model, string prefix)
    {
        Assert.True(Gr2ModelIdleBinding.TryGetSourceEvidence(model, out var executable, out var scenePath));
        Assert.Equal(prefix + "sb_lcp.exe", executable);
        Assert.Equal(prefix + ScenePath, scenePath);
        using var scene = Document(Chain());
        var token = TestContext.Current.CancellationToken;
        var binding = Gr2ModelIdleBinding.MatchSource(model, Convert.FromHexString(VerifiedDigest), scene, token);
        Assert.NotNull(binding);
        Assert.Equal(prefix + "Models/biologist/biologist_idle1.GR2", binding.AnimationPath);
        Assert.Equal(Gr2ModelIdleBinding.Profile, binding.OwnerIdentity);
        Assert.Equal(VerifiedDigest, binding.ExecutableSha256);
        Assert.Null(Gr2ModelIdleBinding.MatchSource(model, [], scene, token));
        using var changed = Document(Chain(ownerCode: "DOOR"));
        Assert.Null(Gr2ModelIdleBinding.MatchSource(model, Convert.FromHexString(VerifiedDigest), changed, token));
    }

    /// <summary>Only a complete canonical source suffix may establish the measured installation boundary.</summary>
    /// <param name="model">An unsafe or unrelated catalog identity.</param>
    [Theory]
    [InlineData("/Models/biologist/biologist_model.GR2")]
    [InlineData("C:/Models/biologist/biologist_model.GR2")]
    [InlineData("game/../Models/biologist/biologist_model.GR2")]
    [InlineData("game//Models/biologist/biologist_model.GR2")]
    [InlineData("game/./Models/biologist/biologist_model.GR2")]
    [InlineData("OtherModels/biologist/biologist_model.GR2")]
    [InlineData("Models/biologist/nested/biologist_model.GR2")]
    public void SourceEvidenceRejectsAliasesAndPartialSuffixes(string model)
    {
        Assert.False(Gr2ModelIdleBinding.TryGetSourceEvidence(model, out var executable, out var scenePath));
        Assert.Empty(executable);
        Assert.Empty(scenePath);
        using var scene = Document(Chain());
        Assert.Null(Gr2ModelIdleBinding.MatchSource(model, Convert.FromHexString(VerifiedDigest), scene,
            TestContext.Current.CancellationToken));
    }

    /// <summary>A canceled source cannot publish a verified idle even when all immutable evidence matches.</summary>
    [Fact]
    public void SourceMatchHonorsCancellation()
    {
        using var scene = Document(Chain());
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => Gr2ModelIdleBinding.MatchSource(
            "Models/biologist/biologist_model.GR2", Convert.FromHexString(VerifiedDigest), scene, canceled.Token));
    }

    /// <summary>A unique measured NPC with the default animation chain resolves the installation-local idle with provenance.</summary>
    [Fact]
    public void VerifiedNpcAndExecutableResolveMeasuredDefaultIdle()
    {
        using var scene = Document(Chain());
        var model = ModelPath();
        var binding = Gr2ModelIdleBinding.Match(model, Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken);

        Assert.NotNull(binding);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(model)!, "biologist_idle1.GR2"), binding.AnimationPath);
        Assert.Equal(Gr2ModelIdleBinding.Profile, binding.OwnerIdentity);
        Assert.Equal(VerifiedDigest, binding.ExecutableSha256);
    }

    /// <summary>Case and slash differences in authored Windows paths preserve the same measured occurrence identity.</summary>
    [Fact]
    public void AuthoredPathCaseAndSeparatorsDoNotChangeIdentity()
    {
        using var scene = Document(Chain(name: "models/BIOLOGIST/biologist_model.GR2"),
            selfPath: "SCENES\\l3d_JELLYFIELDS\\jf_PROF.SB5");
        Assert.NotNull(Gr2ModelIdleBinding.Match(ModelPath(), Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Equivalent normalized filesystem paths retain the measured model identity rather than introducing an alias profile.</summary>
    [Fact]
    public void CanonicallyEquivalentSelectedModelPathIsAccepted()
    {
        using var scene = Document(Chain());
        var path = Path.Combine(Path.GetDirectoryName(ModelPath())!, "unused", "..", "biologist_model.GR2");
        var binding = Gr2ModelIdleBinding.Match(path, Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken);
        Assert.NotNull(binding);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(ModelPath())!, "biologist_idle1.GR2"), binding.AnimationPath);
    }

    /// <summary>An exact executable digest is mandatory even when the source and scene otherwise match.</summary>
    [Fact]
    public void OtherExecutableRevisionsAndIncompleteDigestsAreRejected()
    {
        using var scene = Document(Chain());
        var digest = Convert.FromHexString(VerifiedDigest);
        digest[^1] ^= 1;
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), digest, scene, TestContext.Current.CancellationToken));
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), [], scene, TestContext.Current.CancellationToken));
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), new byte[31], scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Neighboring models, animation files and occurrences outside the measured directory cannot inherit its profile.</summary>
    /// <param name="relative">The selected source path beneath an arbitrary installation root.</param>
    [Theory]
    [InlineData("Models/biologist/biologist_idle1.GR2")]
    [InlineData("Models/biologist/other_model.GR2")]
    [InlineData("Models/other/biologist_model.GR2")]
    [InlineData("Archive/biologist/biologist_model.GR2")]
    [InlineData("Models/biologist/nested/biologist_model.GR2")]
    [InlineData("Models/biologist/../other/biologist_model.GR2")]
    public void OtherSelectedSourceOccurrencesAreRejected(string relative)
    {
        using var scene = Document(Chain());
        var model = Path.Combine(Path.GetTempPath(), "awt-gr2-idle-evidence", relative.Replace('/', Path.DirectorySeparatorChar));
        Assert.Null(Gr2ModelIdleBinding.Match(model, Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>An authored relative name must match the measured model rather than merely ending with its filename.</summary>
    /// <param name="name">An unrelated or traversal-bearing authored model reference.</param>
    [Theory]
    [InlineData("Models\\other\\biologist_model.GR2")]
    [InlineData("Models\\biologist\\biologist_idle1.GR2")]
    [InlineData("..\\Models\\biologist\\biologist_model.GR2")]
    [InlineData("Models\\biologist\\..\\other\\biologist_model.GR2")]
    public void OtherAuthoredModelReferencesAreRejected(string name)
    {
        using var scene = Document(Chain(name: name));
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>The same model name on another engine class does not establish NPC idle semantics.</summary>
    /// <param name="ownerCode">A different scene owner class.</param>
    [Theory]
    [InlineData("PCXX")]
    [InlineData("DOOR")]
    [InlineData("ITEM")]
    public void NonNpcOwnersDoNotAuthorizeDefaultIdle(string ownerCode)
    {
        using var scene = Document(Chain(ownerCode: ownerCode));
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Another NPC serialization revision does not inherit the measured owner's default-animation semantics.</summary>
    [Fact]
    public void DifferentNpcRevisionIsRejected()
    {
        var chain = Chain();
        chain[0] = Record("NPCX", 42, 1432, ModelName);
        using var scene = Document(chain);
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Repeated authored owners are ambiguous even when they agree on the same default animation layout.</summary>
    [Fact]
    public void DuplicateNpcOccurrencesAreRejected()
    {
        using var scene = Document([.. Chain(), .. Chain()]);
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>A second occurrence on another class still makes the selected model's authored binding ambiguous.</summary>
    [Fact]
    public void MatchingNameOnAnotherClassIsNotIgnoredForAmbiguity()
    {
        using var scene = Document([.. Chain(), .. Chain(ownerCode: "DOOR")]);
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Unrelated NPCs neither create ambiguity nor substitute for the measured model's own chain.</summary>
    [Fact]
    public void UnrelatedNpcDoesNotHideUniqueMatchingOwner()
    {
        using var scene = Document([.. Chain(name: "Models\\other\\other_model.GR2"), .. Chain()]);
        Assert.NotNull(Gr2ModelIdleBinding.Match(ModelPath(), Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Missing terminal framing, unconsumed bytes or the wrong scene generation invalidate otherwise matching evidence.</summary>
    [Fact]
    public void IncompleteAndWrongGenerationScenesAreRejected()
    {
        using var missingDone = Document(Chain(), terminated: false);
        using var unconsumed = Document(Chain(), completeBytes: false);
        using var generation2 = Document(Chain(), generation: SceneGeneration.Generation2);
        var digest = Convert.FromHexString(VerifiedDigest);
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), digest, missingDone, TestContext.Current.CancellationToken));
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), digest, unconsumed, TestContext.Current.CancellationToken));
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), digest, generation2, TestContext.Current.CancellationToken));
    }

    /// <summary>The measured NPC in another authored scene cannot supply the profile's required scene evidence.</summary>
    /// <param name="selfPath">A different scene identity.</param>
    [Theory]
    [InlineData("scenes/L3D_jellyfields/JF_other.sb5")]
    [InlineData("scenes/other/JF_prof.sb5")]
    [InlineData("../scenes/L3D_jellyfields/JF_prof.sb5")]
    [InlineData("")]
    public void WrongSceneIdentityIsRejected(string selfPath)
    {
        using var scene = Document(Chain(), selfPath: selfPath);
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Custom animation lists and different ANIM payload sizes cannot silently receive the engine-default clip.</summary>
    /// <param name="version">The ANIM record revision or field count.</param>
    /// <param name="length">The original ANIM extent.</param>
    [Theory]
    [InlineData(9, 290)]
    [InlineData(7, 32)]
    [InlineData(8, 33)]
    public void ChangedAnimationLayoutDoesNotAuthorizeDefaultIdle(int version, int length)
    {
        using var scene = Document(Chain(animationVersion: version, animationLength: length));
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), Convert.FromHexString(VerifiedDigest), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>An ANIM record must belong immediately to the matching NPC's MODL chain rather than appearing elsewhere.</summary>
    [Fact]
    public void MissingOrSeparatedAnimationChainIsRejected()
    {
        var chain = Chain();
        using var missingModel = Document([chain[0], chain[2], chain[3], chain[4]]);
        using var separated = Document([chain[0], chain[1], Record("CAMR", 1, 32), chain[2], chain[3], chain[4]]);
        using var missingIdle = Document(chain[..4]);
        using var missingWalk = Document([chain[0], chain[1], chain[2], chain[4]]);
        var digest = Convert.FromHexString(VerifiedDigest);
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), digest, missingModel, TestContext.Current.CancellationToken));
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), digest, separated, TestContext.Current.CancellationToken));
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), digest, missingIdle, TestContext.Current.CancellationToken));
        Assert.Null(Gr2ModelIdleBinding.Match(ModelPath(), digest, missingWalk, TestContext.Current.CancellationToken));
    }

    /// <summary>Canceled admission performs neither evidence lookup nor a model or clip read.</summary>
    [Fact]
    public void CanceledFindAndMatchRejectBeforeAccess()
    {
        using var scene = Document(Chain());
        var canceled = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => Gr2ModelIdleBinding.Match(ModelPath(),
            Convert.FromHexString(VerifiedDigest), scene, canceled));
        Assert.Throws<OperationCanceledException>(() => Gr2ModelIdleBinding.Find(ModelPath(), cancellationToken: canceled));
    }

    /// <summary>Missing and oversized local executables do not allocate or fingerprint their contents or read any model payload.</summary>
    [Fact]
    public void MissingAndOversizedExecutablesDoNotAuthorizeOrEnterFingerprint()
    {
        using var temporary = new ModelExportTestDirectory();
        var model = Path.Combine(temporary.Root, "Models", "biologist", "biologist_model.GR2");
        Directory.CreateDirectory(Path.GetDirectoryName(model)!);
        var token = TestContext.Current.CancellationToken;
        using var content = new SourceReadFingerprint(token);
        Assert.Null(Gr2ModelIdleBinding.Find(model, content, token));
        using (var executable = File.Create(Path.Combine(temporary.Root, "sb_lcp.exe")))
            executable.SetLength(Gr2ModelIdleBinding.ExecutableLength + 1L);
        Assert.Null(Gr2ModelIdleBinding.Find(model, content, token));
        Assert.Equal(0, content.Count);
        Assert.False(File.Exists(model));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(model)!, "biologist_idle1.GR2")));
    }

    /// <summary>A shorter executable is rejected even if its path matches the required installation layout.</summary>
    [Fact]
    public void TruncatedExecutableDoesNotAuthorizeIdle()
    {
        using var temporary = new ModelExportTestDirectory();
        Directory.CreateDirectory(temporary.Root);
        File.WriteAllBytes(Path.Combine(temporary.Root, "sb_lcp.exe"), [1, 2, 3]);
        Assert.Null(Gr2ModelIdleBinding.Find(Path.Combine(temporary.Root, "Models", "biologist", "biologist_model.GR2"),
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Observed wrong-revision executable bytes change artwork fingerprints and never establish a default clip.</summary>
    [Fact]
    public void ChangedExecutableEvidenceInvalidatesFingerprintWithoutAuthorizingIdle()
    {
        using var temporary = new ModelExportTestDirectory();
        Directory.CreateDirectory(temporary.Root);
        var model = Path.Combine(temporary.Root, "Models", "biologist", "biologist_model.GR2");
        var executable = Path.Combine(temporary.Root, "sb_lcp.exe");
        var bytes = new byte[Gr2ModelIdleBinding.ExecutableLength];
        var token = TestContext.Current.CancellationToken;
        File.WriteAllBytes(executable, bytes);
        using var before = new SourceReadFingerprint(token);
        Assert.Null(Gr2ModelIdleBinding.Find(model, before, token));
        Assert.Equal(1, before.Count);
        bytes[^1] = 1;
        File.WriteAllBytes(executable, bytes);
        using var after = new SourceReadFingerprint(token);
        Assert.Null(Gr2ModelIdleBinding.Find(model, after, token));
        Assert.Equal(1, after.Count);
        Assert.NotEqual(before.Complete(), after.Complete());
        Assert.False(File.Exists(model));
    }

    /// <summary>Creates the default measured NPC chain with realistic record extents and no model payload decoding.</summary>
    /// <param name="ownerCode">The root engine class.</param><param name="name">The authored model reference.</param>
    /// <param name="animationVersion">The ANIM layout revision or field count.</param>
    /// <param name="animationLength">The ANIM payload extent.</param>
    /// <returns>Ordered root, model, animation, walk and idle records.</returns>
    private static SceneRecord[] Chain(string ownerCode = "NPCX", string name = ModelName,
        int animationVersion = 8, int animationLength = 32) =>
    [
        Record(ownerCode, 43, 1432, name), Record("MODL", 3, 16),
        Record("ANIM", animationVersion, animationLength), Record("WALK", 0, 6), Record("IDLE", 0, 34)
    ];

    /// <summary>Creates one materialized record with its inline source name and minimal valid header.</summary>
    /// <param name="code">The engine class code.</param><param name="version">The class version or stored count.</param>
    /// <param name="length">The complete record extent.</param><param name="name">The optional authored model reference.</param>
    /// <param name="extraBlocks">The original record's trailing-block count.</param>
    /// <param name="outfitField">Optional original bytes in the measured BBPL outfit slot at offsets 72 through 103.</param>
    /// <returns>A caller-owned in-memory scene record.</returns>
    private static SceneRecord Record(string code, int version, int length, string name = "", int extraBlocks = 0,
        byte[]? outfitField = null)
    {
        var data = new byte[length];
        Encoding.ASCII.GetBytes(new string(code.Reverse().ToArray())).CopyTo(data, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), checked((ushort)version));
        Encoding.ASCII.GetBytes(name).CopyTo(data, 6);
        outfitField?.CopyTo(data, 72);
        return new SceneRecord { Code = code, Version = version, Offset = 0, Length = length, ExtraBlocks = extraBlocks, Data = data };
    }

    /// <summary>Wraps synthetic records in explicit scene identity and completeness evidence.</summary>
    /// <param name="records">The ordered scene records.</param><param name="selfPath">The authored scene identity.</param>
    /// <param name="generation">The parsed generation.</param><param name="terminated">Whether mandatory DONE framing was observed.</param>
    /// <param name="completeBytes">Whether all bytes were consumed.</param>
    /// <returns>A disposable memory-backed scene requiring no private corpus.</returns>
    private static SceneDocument Document(IReadOnlyList<SceneRecord> records, string selfPath = ScenePath,
        SceneGeneration generation = SceneGeneration.Generation3, bool terminated = true, bool completeBytes = true)
    {
        var length = records.Sum(record => record.Length) + 4;
        return new SceneDocument
        {
            Name = "synthetic-idle.sb5",
            SelfPath = selfPath,
            Generation = generation,
            Records = records,
            HasTerminator = terminated,
            Length = length,
            BytesConsumed = completeBytes ? length : length - 1
        };
    }

    /// <summary>Provides the measured source layout without opening or creating any installation files.</summary>
    /// <returns>The full model path under a synthetic installation root.</returns>
    private static string ModelPath() => Path.Combine(Path.GetTempPath(), "awt-gr2-idle-evidence", "Models", "biologist", "biologist_model.GR2");
}
