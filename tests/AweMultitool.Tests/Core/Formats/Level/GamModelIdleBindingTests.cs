using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Verifies model-to-idle lookup through authored class membership and installation-local executable evidence.</summary>
public sealed class GamModelIdleBindingTests(TestPaths paths)
{
    private const string VerifiedRevision = "67ae58738ac508e7ec81ba4f25c8d4538ec34647383a70449c317faceefd4ceb";
    private const int VerifiedExecutableLength = 1_327_104;

    /// <summary>Source-relative registration keeps evidence and animation inside the same installation prefix without filesystem resolution.</summary>
    /// <param name="model">The exact catalog model identity.</param>
    /// <param name="executable">The required source-local executable evidence.</param>
    /// <param name="animation">The registered source-local idle path.</param>
    [Theory]
    [InlineData("grn/jimmybase.grn", "Neutron2.exe", "grn/jimmyidle.grn")]
    [InlineData("installed/game/GRN/CINDYBASE.GRN", "installed/game/Neutron2.exe", "installed/game/GRN/cindyidle.grn")]
    [InlineData("game\\grn\\jimmybase.grn", "game/Neutron2.exe", "game/grn/jimmyidle.grn")]
    public void SourceRegistrationRetainsItsInstallationPrefix(string model, string executable, string animation)
    {
        var candidate = GamClassTable.GetSourceModelIdleCandidate(model);
        Assert.NotNull(candidate);
        Assert.Equal(executable, candidate.ExecutablePath);
        Assert.Equal(VerifiedExecutableLength, GamClassTable.SourceModelIdleExecutableLength);
        var verified = GamClassTable.MatchVerifiedIdleForSourceModel(model, Convert.FromHexString(VerifiedRevision));
        Assert.Equal(candidate, verified);
        var binding = ModelIdleBinding.FromSourceRegistration(model, verified!);
        Assert.Equal(animation, binding.AnimationPath);
        Assert.Equal(candidate.Code, binding.OwnerIdentity);
        var changed = Convert.FromHexString(VerifiedRevision);
        changed[0] ^= 1;
        Assert.Null(GamClassTable.MatchVerifiedIdleForSourceModel(model, changed));
        Assert.Null(GamClassTable.MatchVerifiedIdleForSourceModel(model, []));
    }

    /// <summary>Unsafe aliases and unrelated source suffixes cannot authorize physical or cross-source idle lookup.</summary>
    /// <param name="path">A source path that is unsafe or outside the authored membership profile.</param>
    [Theory]
    [InlineData("/grn/jimmybase.grn")]
    [InlineData("C:/grn/jimmybase.grn")]
    [InlineData("../grn/jimmybase.grn")]
    [InlineData("game/../grn/jimmybase.grn")]
    [InlineData("game//grn/jimmybase.grn")]
    [InlineData("game/./grn/jimmybase.grn")]
    [InlineData("models/jimmybase.grn")]
    [InlineData("grn/nested/jimmybase.grn")]
    public void SourceRegistrationRejectsUnsafeAndUnrelatedPaths(string path)
    {
        Assert.Null(GamClassTable.GetSourceModelIdleCandidate(path));
        Assert.Null(GamClassTable.MatchVerifiedIdleForSourceModel(path, Convert.FromHexString(VerifiedRevision)));
    }

    /// <summary>Source-relative matching retains the same ambiguity rejection as installed-model matching.</summary>
    [Fact]
    public void SourceRegistrationRejectsAmbiguousCatalogRoles()
    {
        var one = Entry("ONE1", Registration("authored-idle.grn"));
        var two = Entry("TWO2", Registration("authored-idle.grn"));
        Assert.NotNull(GamClassTable.GetSourceModelIdleCandidate("game/grn/chosen.grn", [one]));
        Assert.Null(GamClassTable.GetSourceModelIdleCandidate("game/grn/chosen.grn", [one, two]));
        Assert.Null(GamClassTable.MatchVerifiedIdleForSourceModel("game/grn/chosen.grn",
            Convert.FromHexString(VerifiedRevision), [one, two]));
    }

    /// <summary>Exact catalog membership selects the registered IDLE without deriving a neighboring filename.</summary>
    /// <param name="model">The selected authored member.</param>
    /// <param name="code">The class with verified registration evidence.</param>
    /// <param name="clip">The exact registered source.</param>
    [Theory]
    [InlineData("jimmybase.grn", "3AIJ", "jimmyidle.grn")]
    [InlineData("CINDYBASE.GRN", "3CIN", "cindyidle.grn")]
    public void AuthoredModelMembershipSelectsTheVerifiedRegistration(string model, string code, string clip)
    {
        var source = ModelPath(model);
        var binding = GamClassTable.MatchVerifiedIdleForModel(source, Convert.FromHexString(VerifiedRevision));

        Assert.NotNull(binding);
        Assert.Equal(code, binding.Code);
        Assert.Equal(clip, binding.Registration.File);
        Assert.Equal("IDLE", binding.Registration.Tag);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(source))!, "Neutron2.exe"), binding.ExecutablePath);
    }

    /// <summary>The selected idle clip itself, guessed filenames and foreign folder occurrences cannot supply a model binding.</summary>
    /// <param name="relative">An ineligible selected source occurrence.</param>
    [Theory]
    [InlineData("grn/jimmyidle.grn")]
    [InlineData("grn/cindyidle.grn")]
    [InlineData("grn/jimmy.grn")]
    [InlineData("grn/unknownbase.grn")]
    [InlineData("Models/jimmybase.grn")]
    [InlineData("grn/nested/cindybase.grn")]
    public void UnregisteredOrIncorrectSourceOccurrencesAreRejected(string relative)
    {
        var source = Path.Combine(Path.GetTempPath(), "awt-model-idle-catalog", relative.Replace('/', Path.DirectorySeparatorChar));
        Assert.Null(GamClassTable.MatchVerifiedIdleForModel(source, Convert.FromHexString(VerifiedRevision)));
    }

    /// <summary>A heuristic base model and an unverified registration cannot substitute for exact authored membership.</summary>
    [Fact]
    public void HeuristicModelAndUnverifiedRoleDoNotAuthorizeAClip()
    {
        var source = ModelPath("chosen.grn");
        var digest = Convert.FromHexString(VerifiedRevision);
        var heuristicOnly = new GamClassEntry
        {
            Code = "TEST",
            Class = "Synthetic",
            Grn = "chosen.grn",
            AnimationRegistrations = [Registration("authored-idle.grn")]
        };
        Assert.Null(GamClassTable.MatchVerifiedIdleForModel(source, digest, [heuristicOnly]));
        var unverified = Entry("TEST", new GamAnimationRegistration("IDLE", "authored-idle.grn", "0x1", "0x2"));
        Assert.Null(GamClassTable.MatchVerifiedIdleForModel(source, digest, [unverified]));
        var wrongTag = Entry("TEST", Registration("authored-idle.grn") with { Tag = "WALK" });
        Assert.Null(GamClassTable.MatchVerifiedIdleForModel(source, digest, [wrongTag]));
    }

    /// <summary>Repeated role declarations within or across matching classes remain ambiguous even when filenames agree.</summary>
    [Fact]
    public void AmbiguousVerifiedRegistrationsAreRejected()
    {
        var source = ModelPath("chosen.grn");
        var digest = Convert.FromHexString(VerifiedRevision);
        var first = Entry("ONE1", Registration("authored-idle.grn"));
        Assert.NotNull(GamClassTable.MatchVerifiedIdleForModel(source, digest, [first]));
        var second = Entry("TWO2", Registration("authored-idle.grn"));
        Assert.Null(GamClassTable.MatchVerifiedIdleForModel(source, digest, [first, second]));
        var multiple = Entry("ONE1", Registration("first.grn"), Registration("second.grn"));
        Assert.Null(GamClassTable.MatchVerifiedIdleForModel(source, digest, [multiple]));
    }

    /// <summary>Catalog registration filenames cannot escape the selected installation's grn directory.</summary>
    /// <param name="clip">An invalid registered source path or extension.</param>
    [Theory]
    [InlineData("../idle.grn")]
    [InlineData("other\\idle.grn")]
    [InlineData("C:idle.grn")]
    [InlineData("idle.gr2")]
    public void RegisteredClipMustBeALocalGranny1Filename(string clip)
    {
        Assert.Null(GamClassTable.MatchVerifiedIdleForModel(ModelPath("chosen.grn"),
            Convert.FromHexString(VerifiedRevision), [Entry("TEST", Registration(clip))]));
    }

    /// <summary>A model association never inherits evidence from another executable revision.</summary>
    [Fact]
    public void IncorrectExecutableDigestIsRejected()
    {
        var digest = Convert.FromHexString(VerifiedRevision);
        digest[0] ^= 1;
        Assert.Null(GamClassTable.MatchVerifiedIdleForModel(ModelPath("jimmybase.grn"), digest));
        Assert.Null(GamClassTable.MatchVerifiedIdleForModel(ModelPath("jimmybase.grn"), []));
    }

    /// <summary>Observed executable bytes enter the cache transcript even when their digest fails verification.</summary>
    [Fact]
    public void ChangedEvidenceProducesDifferentFingerprintsAndNeverAuthorizesAClip()
    {
        using var temporary = new ModelExportTestDirectory();
        Directory.CreateDirectory(Path.Combine(temporary.Root, "grn"));
        var model = Path.Combine(temporary.Root, "grn", "jimmybase.grn");
        var executable = Path.Combine(temporary.Root, "Neutron2.exe");
        var bytes = new byte[VerifiedExecutableLength];
        var token = TestContext.Current.CancellationToken;
        File.WriteAllBytes(executable, bytes);
        using var before = new SourceReadFingerprint(token);
        Assert.Null(GamClassTable.FindVerifiedIdleForModel(model, before, token));
        Assert.Equal(1, before.Count);
        bytes[0] = 1;
        File.WriteAllBytes(executable, bytes);
        using var after = new SourceReadFingerprint(token);
        Assert.Null(GamClassTable.FindVerifiedIdleForModel(model, after, token));
        Assert.Equal(1, after.Count);
        Assert.NotEqual(before.Complete(), after.Complete());
        Assert.Throws<OperationCanceledException>(() => GamClassTable.FindVerifiedIdleForModel(model,
            cancellationToken: new CancellationToken(true)));
    }

    /// <summary>Wrong-sized executable candidates are rejected without buffering their payload.</summary>
    [Fact]
    public void MissingAndWrongSizedEvidenceDoNotReadModelOrClipPayloads()
    {
        using var temporary = new ModelExportTestDirectory();
        Directory.CreateDirectory(Path.Combine(temporary.Root, "grn"));
        var model = Path.Combine(temporary.Root, "grn", "jimmybase.grn");
        using var content = new SourceReadFingerprint(TestContext.Current.CancellationToken);
        Assert.Null(GamClassTable.FindVerifiedIdleForModel(model, content, TestContext.Current.CancellationToken));
        File.WriteAllBytes(Path.Combine(temporary.Root, "Neutron2.exe"), [1, 2, 3]);
        Assert.Null(GamClassTable.FindVerifiedIdleForModel(model, content, TestContext.Current.CancellationToken));
        Assert.Equal(0, content.Count);
        Assert.False(File.Exists(model));
    }

    /// <summary>The installed Jimmy and Cindy associations verify the same bytes recorded for thumbnail invalidation.</summary>
    [CorpusFact]
    public void InstalledModelsRetainExactExecutableEvidenceInTheFingerprint()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "Jimmy vs Negatron is not staged.");
        var token = TestContext.Current.CancellationToken;
        foreach (var actor in new[] { "jimmy", "cindy" })
        {
            var model = build.File("grn/" + actor + "base.grn");
            Assert.SkipUnless(model is not null, "The registered body model is unavailable.");
            using var observed = new SourceReadFingerprint(token);
            var binding = GamClassTable.FindVerifiedIdleForModel(model, observed, token);
            Assert.NotNull(binding);
            Assert.Equal(actor + "idle.grn", binding.Registration.File);
            Assert.Equal(1, observed.Count);
            using var expected = new SourceReadFingerprint(token);
            expected.Record(binding.ExecutablePath, File.ReadAllBytes(binding.ExecutablePath));
            Assert.Equal(expected.Complete(), observed.Complete());
        }
    }

    /// <summary>Creates a synthetic class whose membership is explicit and independent of its heuristic base field.</summary>
    /// <param name="code">The unique catalog class identity.</param>
    /// <param name="registrations">The exact authored role declarations.</param>
    /// <returns>An isolated catalog row.</returns>
    private static GamClassEntry Entry(string code, params GamAnimationRegistration[] registrations) => new()
    {
        Code = code,
        Class = "Synthetic",
        GrnFiles = ["chosen.grn"],
        AnimationRegistrations = registrations
    };

    /// <summary>Creates a verified synthetic role for a source filename.</summary>
    /// <param name="file">The registered source.</param>
    /// <returns>A registration using the IDLE role.</returns>
    private static GamAnimationRegistration Registration(string file) => new("IDLE", file, "0x1", "0x2", true);

    /// <summary>Builds a source identity without creating or reading a model.</summary>
    /// <param name="file">The selected filename.</param>
    /// <returns>A direct child of an installation's grn directory.</returns>
    private static string ModelPath(string file) => Path.Combine(Path.GetTempPath(), "awt-model-idle-catalog", "grn", file);
}
