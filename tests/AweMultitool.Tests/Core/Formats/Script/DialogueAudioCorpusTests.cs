using AweMultitool.Core.Formats.Script;
using AweMultitool.Tests.Helpers;

namespace AweMultitool.Tests.Core.Formats.Script;

public sealed class DialogueAudioCorpusTests(TestPaths paths)
{
    [Fact]
    public void LcpFrontSceneRetainsExactTableRowAndOriginalAudioHash()
    {
        var path = Path.Combine(LcpRoot(), "Dialogue", "BM_Front.sbt");
        Assert.SkipUnless(File.Exists(path), "The LCP PC dialogue fixture is unavailable.");
        var report = DialogueAudioResolver.Load(path, TestContext.Current.CancellationToken);
        Assert.Equal("258dbede1741eedea8ffc20bb0fba3c89d9383418b27588461bc002e745beb21", report.TableSha256);
        var first = report.Rows.Single(row => row.LineIndex == 1);
        Assert.Equal(DialogueAudioStatus.Matched, first.Status);
        Assert.Equal("BM_Front", first.Scene);
        Assert.Equal("VO/BM_Front/BM_Frontaaa.sbv", first.ExpectedPath);
        Assert.Equal("manager", first.Speaker);
        var candidate = Assert.Single(first.Candidates);
        Assert.Equal("9019ca3385dbf7c7ad6bbc0950274a714aaf242b4eb0e76fc6a538e84ce81f63", candidate.Sha256);
        Assert.NotEmpty(DialogueAudioResolver.ReadAudio(candidate, TestContext.Current.CancellationToken));
    }

    [CorpusFact]
    public void AllLcpDialogueTablesReportTheirResolutionCoverage()
    {
        var root = LcpRoot();
        Assert.SkipUnless(Directory.Exists(root), "The LCP PC corpus is unavailable.");
        var files = Directory.GetFiles(Path.Combine(root, "Dialogue"), "*.sbt");
        Assert.Equal(99, files.Length);
        var rows = files.SelectMany(path => DialogueAudioResolver.Load(path, TestContext.Current.CancellationToken).Rows).ToArray();
        Assert.Equal(3148, rows.Length);
        Assert.Equal(1913, rows.Count(row => row.Status == DialogueAudioStatus.Unsupported));
        Assert.Equal(1082, rows.Count(row => row.Status == DialogueAudioStatus.Matched));
        Assert.Equal(140, rows.Count(row => row.Status == DialogueAudioStatus.Missing));
        Assert.Equal(13, rows.Count(row => row.Status == DialogueAudioStatus.Ambiguous));
        Assert.All(rows.Where(row => row.Status == DialogueAudioStatus.Matched), row => Assert.Single(row.Candidates));
        Assert.Contains(rows, row => row.Status == DialogueAudioStatus.Missing);
    }

    private string LcpRoot() => Path.Combine(paths.SampleBuildsDir ?? "missing-corpus",
        "SpongeBob SquarePants Lights Camera Pants (2005-9-16, PC - Final)", "DATA1");
}
