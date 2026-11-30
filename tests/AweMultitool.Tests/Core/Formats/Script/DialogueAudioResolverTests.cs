using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Tests.Helpers;

namespace AweMultitool.Tests.Core.Formats.Script;

public sealed class DialogueAudioResolverTests : IDisposable
{
    private const string Header = "Scene\tConver.\tThread\tNest\tSpeaker\tLine";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "AweDialogue-" + Guid.NewGuid().ToString("N"));
    public DialogueAudioResolverTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void ExactScenePathWinsOverRepeatedBasenamesAndPreservesOriginalIdentity()
    {
        var table = WriteTable("scene", "scene\ta\ta\ta\tspeaker\tWords");
        var expected = WaveTestData.Create(0x11);
        Write("VO/scene/sceneaaa.sbv", expected);
        Write("VO/elsewhere/sceneaaa.sbv", WaveTestData.Create(0x22));
        var report = DialogueAudioResolver.Load(table, TestContext.Current.CancellationToken);
        var row = Assert.Single(report.Rows);
        Assert.Equal(DialogueAudioStatus.Matched, row.Status);
        Assert.Equal("Dialogue/scene.sbt#line=1", row.Id);
        Assert.Equal("VO/scene/sceneaaa.sbv", row.ExpectedPath);
        Assert.Equal(expected, DialogueAudioResolver.ReadAudio(Assert.Single(row.Candidates), TestContext.Current.CancellationToken));
        Assert.Equal(Hash(File.ReadAllBytes(table)), report.TableSha256);
    }

    [Fact]
    public void MissingUnsupportedAndDuplicateRowIdentitiesRemainExplicit()
    {
        var table = WriteTable("scene", "scene\ta\ta\ta\tspeaker\tone", "scene\ta\ta\tb\tspeaker\ttwo",
            "scene\t1\ta\ta\tspeaker\tunverified", "scene\ta\ta\ta\tspeaker\tconflicting text");
        Write("VO/scene/sceneaaa.sbv", WaveTestData.Create(0x11));
        var report = DialogueAudioResolver.Load(table, TestContext.Current.CancellationToken);
        Assert.Equal([DialogueAudioStatus.Ambiguous, DialogueAudioStatus.Missing, DialogueAudioStatus.Unsupported,
            DialogueAudioStatus.Ambiguous], report.Rows.Select(row => row.Status));
        var json = DialogueAudioCommand.ToJson(report, report.Rows);
        Assert.Equal("Ambiguous", json["rows"]![0]!["status"]!.GetValue<string>());
        Assert.Equal("Missing", json["rows"]![1]!["status"]!.GetValue<string>());
        Assert.Null(json["rows"]![2]!["expectedPath"]);
    }

    [Fact]
    public void CaseCollidingCandidatesRemainAmbiguousAndForeignInstallIsExcluded()
    {
        var path = WriteTable("scene", "scene\ta\ta\ta\tspeaker\tone");
        Write("VO/scene/sceneaaa.sbv", WaveTestData.Create(0x11));
        var original = DialogueAudioResolver.Load(path, TestContext.Current.CancellationToken);
        var candidate = original.Rows.Single().Candidates.Single();
        var second = candidate with
        {
            Audio = candidate.Audio with
            {
                SourcePath = Path.Combine(_root, "VO", "SCENE", "SCENEAAA.SBV"),
                RelativePath = "VO/SCENE/SCENEAAA.SBV"
            }
        };
        var parsed = ScriptTableFile.Parse(File.ReadAllBytes(path));
        var collided = DialogueAudioResolver.Resolve(_root, path, original.TableSha256, parsed, [candidate, second], TestContext.Current.CancellationToken);
        Assert.Equal(DialogueAudioStatus.Ambiguous, collided.Rows.Single().Status);
        Assert.Equal(2, collided.Rows.Single().Candidates.Count);
        var foreign = candidate with { Audio = candidate.Audio with { SourcePath = Path.Combine(_root, "..", "foreign", "sceneaaa.sbv") } };
        var missing = DialogueAudioResolver.Resolve(_root, path, original.TableSha256, parsed, [foreign], TestContext.Current.CancellationToken);
        Assert.Equal(DialogueAudioStatus.Missing, missing.Rows.Single().Status);
    }

    [Fact]
    public void ChangedOrAppendedAudioCannotBePlayedFromAnOldReport()
    {
        var path = WriteTable("scene", "scene\ta\ta\ta\tspeaker\tone");
        var sound = Write("VO/scene/sceneaaa.sbv", WaveTestData.Create(0x11));
        var candidate = DialogueAudioResolver.Load(path, TestContext.Current.CancellationToken).Rows.Single().Candidates.Single();
        File.WriteAllBytes(sound, WaveTestData.Create(0x22));
        Assert.Throws<IOException>(() => DialogueAudioResolver.ReadAudio(candidate, TestContext.Current.CancellationToken));
        File.WriteAllBytes(sound, [.. WaveTestData.Create(0x11), 0]);
        Assert.Throws<IOException>(() => DialogueAudioResolver.ReadAudio(candidate, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void CancellationPrecedesDiscoveryAndUnverifiedExtensionNeverMatches()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => DialogueAudioResolver.Load("absent.sbt", canceled.Token));
        Assert.Throws<OperationCanceledException>(() => DialogueAudioResolver.Resolve(_root,
            Path.Combine(_root, "Dialogue", "empty.sbt"), "empty", ScriptTableFile.Parse([0, 0]), [], canceled.Token));
        var path = WriteTable("scene", "scene\ta\ta\ta\tspeaker\tone");
        var unsupported = Path.ChangeExtension(path, ".sb3");
        File.Copy(path, unsupported);
        Write("VO/scene/sceneaaa.sbv", WaveTestData.Create(0x11));
        Assert.Equal(DialogueAudioStatus.Unsupported, DialogueAudioResolver.Load(unsupported, TestContext.Current.CancellationToken).Rows.Single().Status);
    }

    [Fact]
    public void CliExportsOnlyAnExplicitUniqueRowAndRefusesOverwrite()
    {
        var path = WriteTable("scene", "scene\ta\ta\ta\tspeaker\tone", "scene\ta\ta\tb\tspeaker\ttwo");
        var bytes = WaveTestData.Create(0x11);
        Write("VO/scene/sceneaaa.sbv", bytes);
        var output = Path.Combine(_root, "output");
        using var standard = new StringWriter();
        using var error = new StringWriter();
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(2, DialogueAudioCommand.Execute(path, null, output, standard, error, token));
        Assert.False(Directory.Exists(output));
        Assert.Equal(0, DialogueAudioCommand.Execute(path, 1, output, standard, error, token));
        var destination = Path.Combine(output, "VO", "scene", "sceneaaa.wav");
        Assert.Equal(bytes, File.ReadAllBytes(destination));
        standard.GetStringBuilder().Clear();
        Assert.Equal(1, DialogueAudioCommand.Execute(path, 1, output, standard, error, token));
        Assert.NotNull(JsonNode.Parse(standard.ToString())!["exportError"]);
        Assert.Equal(bytes, File.ReadAllBytes(destination));
        Assert.Empty(Directory.GetFiles(output, "*.tmp", SearchOption.AllDirectories));
        Assert.Equal(1, DialogueAudioCommand.Execute(path, 2, output, TextWriter.Null, error, token));
        Assert.Equal(2, DialogueAudioCommand.Execute(path, 100, null, TextWriter.Null, error, token));
        Assert.True(Program.IsCliMode(["dialogue-audio"]));
    }

    private string WriteTable(string scene, params string[] rows)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
        writer.Write((ushort)(rows.Length + 1));
        foreach (var line in new[] { Header }.Concat(rows))
        {
            var bytes = Encoding.ASCII.GetBytes(line + "\n");
            writer.Write((ushort)bytes.Length);
            writer.Write(bytes.Select(value => (byte)(value ^ 0x30)).ToArray());
        }
        writer.Flush();
        return Write($"Dialogue/{scene}.sbt", buffer.ToArray());
    }

    private string Write(string relative, byte[] bytes)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
