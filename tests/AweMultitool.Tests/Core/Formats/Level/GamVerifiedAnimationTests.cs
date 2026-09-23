using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Checks exact authored registration identity without requiring proprietary executable fixtures.</summary>
public sealed class GamVerifiedAnimationTests
{
    private const string VerifiedRevision = "67ae58738ac508e7ec81ba4f25c8d4538ec34647383a70449c317faceefd4ceb";

    /// <summary>Only the independently observed class/file/tag pairs acquire the verified role.</summary>
    [Theory]
    [InlineData("jimmyidle.grn", "3AIJ", "C3DAIJimmy", "0x416f4e", "0x416af0")]
    [InlineData("cindyidle.grn", "3CIN", "C3DCindy", "0x42799f", "0x427600")]
    public void ExactSelectedSourceRetainsClassAndInstructionEvidence(
        string file, string code, string className, string site, string function)
    {
        var install = Path.Combine(Path.GetTempPath(), "awt-verified-catalog");
        var source = Path.Combine(install, "grn", file);
        var result = GamClassTable.MatchVerifiedIdle(source, Convert.FromHexString(VerifiedRevision));

        Assert.NotNull(result);
        Assert.Equal(GamGame.JimmyNegatron, result.Game);
        Assert.Equal(code, result.Code);
        Assert.Equal(className, result.Class);
        Assert.Equal(new GamAnimationRegistration("IDLE", file, site, function, true), result.Registration);
        Assert.Equal("Neutron2.exe", result.Executable);
        Assert.Equal(Path.Combine(install, "Neutron2.exe"), result.ExecutablePath);
        Assert.Equal(VerifiedRevision, result.ExecutableSha256);
    }

    /// <summary>A plausible filename, alternate folder or another registered animation does not establish the IDLE role.</summary>
    [Theory]
    [InlineData("grn", "jimmybase.grn")]
    [InlineData("grn", "jimmyfullstop.grn")]
    [InlineData("grn", "cindyloveidle.grn")]
    [InlineData("grn", "biologist_idle1.GR2")]
    [InlineData("Models", "jimmyidle.grn")]
    [InlineData("grn/nested", "cindyidle.grn")]
    public void OtherSourceOccurrencesDoNotAcquireTheVerifiedRole(string folder, string file)
    {
        var source = Path.Combine(Path.GetTempPath(), "awt-verified-catalog",
            folder.Replace('/', Path.DirectorySeparatorChar), file);
        Assert.Null(GamClassTable.MatchVerifiedIdle(source, Convert.FromHexString(VerifiedRevision)));
    }

    /// <summary>Same-path files from a changed executable revision retain explicit base-pose behavior.</summary>
    [Fact]
    public void DifferentOrMissingRevisionCannotAuthorizeTheRole()
    {
        var source = Path.Combine(Path.GetTempPath(), "awt-verified-catalog", "grn", "jimmyidle.grn");
        var changed = Convert.FromHexString(VerifiedRevision);
        changed[0] ^= 1;
        Assert.Null(GamClassTable.MatchVerifiedIdle(source, changed));
        Assert.Null(GamClassTable.MatchVerifiedIdle(source, []));
    }

    /// <summary>Case-insensitive engine filenames preserve the exact authored spelling in returned evidence.</summary>
    [Fact]
    public void FilenameCaseDoesNotRewriteAuthoredEvidence()
    {
        var source = Path.Combine(Path.GetTempPath(), "awt-verified-catalog", "GRN", "CINDYIDLE.GRN");
        var result = GamClassTable.MatchVerifiedIdle(source, Convert.FromHexString(VerifiedRevision));
        Assert.NotNull(result);
        Assert.Equal("cindyidle.grn", result.Registration.File);
    }

    /// <summary>A filename-only installation never inherits an executable's role, and evidence reading honors cancellation.</summary>
    [Fact]
    public void MissingExecutableAndCanceledEvidenceRetainTheGuard()
    {
        var source = Path.Combine(Path.GetTempPath(), "awt-verified-catalog-" + Guid.NewGuid().ToString("N"),
            "grn", "jimmyidle.grn");
        var token = TestContext.Current.CancellationToken;
        using var content = new SourceReadFingerprint(token);
        Assert.Null(GamClassTable.FindVerifiedIdle(source, content, token));
        Assert.Equal(0, content.Count);
        Assert.Throws<OperationCanceledException>(() =>
            GamClassTable.FindVerifiedIdle(source, content, new CancellationToken(true)));
    }
}
