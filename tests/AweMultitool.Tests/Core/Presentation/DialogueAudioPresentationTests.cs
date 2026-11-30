using System.Globalization;
using System.Text;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Presentation.Scripts;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Documents;

namespace AweMultitool.Tests.Core.Presentation;

/// <summary>Checks source-bound dialogue evidence through real table decoding, resolution and shared documents.</summary>
public sealed class DialogueAudioPresentationTests
{
    /// <summary>Every resolver outcome retains the selected parsed occurrence and raw fields without promoting ambiguous candidates.</summary>
    [Fact]
    public void AllResolutionStatesRetainOriginalLineIdentityAndFields()
    {
        using var directory = new ModelExportTestDirectory();
        var (presentation, read, report) = Create(directory.Root);
        var strings = AppStrings.Create(CultureInfo.GetCultureInfo("en-US"));
        DialogueAudioStatus[] expected = [DialogueAudioStatus.Ambiguous, DialogueAudioStatus.Ambiguous,
            DialogueAudioStatus.Missing, DialogueAudioStatus.Unsupported, DialogueAudioStatus.Matched];
        Assert.Equal(expected, report.Rows.Select(row => row.Status));

        foreach (var binding in report.Rows)
        {
            var line = read.Table.Lines[binding.LineIndex];
            var original = presentation.Line(read.Table, line);
            var details = presentation.Line(read.Table, line, report, read.Sha256);
            Assert.Same(original.Domain, details.Domain);
            Assert.Equal(original.Target, details.Target);
            Assert.Equal(original.Title.Resolve(strings), details.Title.Resolve(strings));
            Assert.Equal(original.Caption!.Resolve(strings), details.Caption!.Resolve(strings));
            Assert.Equal(original.Facts.Select(row => row.Value.Resolve(strings)),
                details.Facts.Take(original.Facts.Count).Select(row => row.Value.Resolve(strings)));
            Assert.Equal(line.Fields, details.Properties.Select(row => row.Value.Resolve(strings)));
            Assert.Equal(binding.Status.ToString(), details.Facts[^2].Value.Resolve(strings));
            Assert.Equal(binding.Candidates.Count.ToString(CultureInfo.InvariantCulture), details.Facts[^1].Value.Resolve(strings));
            var resolution = details.Sections[0];
            Assert.Equal(binding.Reason, resolution.Properties[0].Value.Resolve(strings));
            Assert.Equal(report.Profile, resolution.Properties[1].Value.Resolve(strings));
            Assert.Equal(report.SourceRoot, resolution.Properties[2].Value.Resolve(strings));
            Assert.Equal(report.TablePath, resolution.Properties[3].Value.Resolve(strings));
            Assert.Equal(read.Sha256, resolution.Properties[4].Value.Resolve(strings));
            Assert.Equal(binding.Id, resolution.Properties[5].Value.Resolve(strings));
            Assert.Equal(binding.LineIndex.ToString(CultureInfo.InvariantCulture), resolution.Properties[6].Value.Resolve(strings));
            Assert.Equal(binding.ExpectedPath ?? "No supported path", resolution.Properties[7].Value.Resolve(strings));
            Assert.Empty(details.Links);
            Assert.Empty(details.Incoming);
        }

        Assert.NotEqual(presentation.Line(read.Table, read.Table.Lines[1], report, read.Sha256).Target,
            presentation.Line(read.Table, read.Table.Lines[2], report, read.Sha256).Target);
        Assert.Equal(expected, report.Rows.Select(row => row.Status));
    }

    /// <summary>All conflicting candidates preserve original paths, order and digest evidence while only labels and statuses localize.</summary>
    [Fact]
    public void CandidateEvidenceRemainsExactAcrossLanguageChanges()
    {
        using var directory = new ModelExportTestDirectory();
        var (presentation, read, report) = Create(directory.Root);
        var binding = report.Rows[0];
        var original = presentation.Line(read.Table, read.Table.Lines[1]);
        var details = DialogueAudioPresentation.AddTo(original, report, binding);
        var strings = AppStrings.Create(CultureInfo.GetCultureInfo("en-US"));
        var pseudo = AppStrings.Create(CultureInfo.GetCultureInfo("en-US"), pseudoLocalize: true);

        Assert.Same(original.Target, details.Target);
        Assert.Same(original.Domain, details.Domain);
        Assert.NotEqual(details.Facts[^2].Name.Resolve(strings), details.Facts[^2].Name.Resolve(pseudo));
        Assert.NotEqual(details.Facts[^2].Value.Resolve(strings), details.Facts[^2].Value.Resolve(pseudo));
        Assert.NotEqual(details.Sections[0].Title.Resolve(strings), details.Sections[0].Title.Resolve(pseudo));
        Assert.Equal("Multiple source rows declare the same scene/conversation/thread/nest identity.",
            details.Sections[0].Properties[0].Value.Resolve(pseudo));
        Assert.Equal("2", details.Facts[^1].Value.Resolve(strings));
        var candidates = details.Sections.Skip(1).ToArray();
        Assert.Collection(candidates,
            section => Assert.Equal("Voice candidate 1", section.Title.Resolve(strings)),
            section => Assert.Equal("Voice candidate 2", section.Title.Resolve(strings)));
        for (var index = 0; index < binding.Candidates.Count; index++)
        {
            var candidate = binding.Candidates[index];
            var properties = candidates[index].Properties;
            string[] expected = [candidate.Audio.RelativePath, candidate.Audio.SourcePath, candidate.Sha256,
                candidate.Audio.Length.ToString(CultureInfo.InvariantCulture), candidate.Audio.Origin.ToString()];
            Assert.Equal(expected, properties.Select(row => row.Value.Resolve(strings)));
            Assert.Equal(expected, properties.Select(row => row.Value.Resolve(pseudo)));
            Assert.All(properties, row => Assert.NotEqual(row.Name.Resolve(strings), row.Name.Resolve(pseudo)));
        }
        Assert.NotEqual(candidates[0].Properties[0].Value.Resolve(strings), candidates[1].Properties[0].Value.Resolve(strings));
        Assert.Equal(original.Properties.Select(row => row.Value.Resolve(strings)),
            details.Properties.Select(row => row.Value.Resolve(pseudo)));
    }

    /// <summary>Foreign bytes, paths and row objects cannot be attached to an equal-looking selected line or replacement generation.</summary>
    [Fact]
    public void ForeignReportAndLineIdentityAreRejected()
    {
        using var directory = new ModelExportTestDirectory();
        var (presentation, read, report) = Create(directory.Root);
        var line = read.Table.Lines[1];
        var original = presentation.Line(read.Table, line);
        DialogueAudioReport[] invalid =
        [
            report with { TableSha256 = new string('0', 64) },
            report with { TablePath = "Dialogue/other.sbt" },
            report with { SourceRoot = Path.Combine(directory.Root, "replacement") },
            report with { Rows = report.Rows.Skip(1).ToArray() },
            report with { Rows = [report.Rows[0], report.Rows[0]] }
        ];
        foreach (var foreign in invalid)
            Assert.Throws<ArgumentException>(() => presentation.Line(read.Table, line, foreign, read.Sha256));
        Assert.Throws<ArgumentException>(() => DialogueAudioPresentation.AddTo(original, report, report.Rows[0] with { }));
        var reparsed = ReadTable();
        Assert.Throws<ArgumentException>(() => presentation.Line(read.Table, reparsed.Table.Lines[1], report, read.Sha256));
        var replacement = new ScriptsPresentation(GamScriptCatalog.Load(directory.Root, TestContext.Current.CancellationToken),
            [new(Path.Combine(directory.Root, "Dialogue", "scene.sbt"), "scene", reparsed.Table)], new object(), 2);
        var fresh = replacement.Line(reparsed.Table, reparsed.Table.Lines[1], report, reparsed.Sha256);
        Assert.NotSame(original.Domain, fresh.Domain);
        Assert.NotEqual(original.Target, fresh.Target);
        Assert.Throws<ArgumentException>(() => replacement.Line(reparsed.Table, line, report, read.Sha256));
        Assert.Empty(original.Sections);
    }

    /// <summary>Evidence publication respects the existing shared row limit and leaves the original document intact on refusal.</summary>
    [Fact]
    public void ExcessiveEvidenceCannotPartiallyReplaceOriginalDetails()
    {
        using var directory = new ModelExportTestDirectory();
        var (presentation, read, report) = Create(directory.Root);
        var original = presentation.Line(read.Table, read.Table.Lines[1]);
        var property = new DocumentProperty(DocumentText.Raw("original"), DocumentText.Raw("retained"));
        var full = new StructuredDocument(original.Domain, original.Title, original.Target,
            facts: Enumerable.Repeat(property, StructuredDocument.MaximumRows));

        Assert.Throws<ArgumentOutOfRangeException>(() => DialogueAudioPresentation.AddTo(full, report, report.Rows[0]));
        Assert.Equal(StructuredDocument.MaximumRows, full.Facts.Count);
        Assert.Same(property, full.Facts[^1]);
        Assert.Empty(full.Sections);
    }

    /// <summary>Builds the real resolver's five-row report with duplicate bindings, case-colliding candidates and a unique match.</summary>
    /// <param name="root">The fixture-owned catalog root; no game or voice files are opened.</param>
    /// <returns>The admitted presentation, exact encoded-table read and resolved report.</returns>
    private static (ScriptsPresentation Presentation, ScriptTableReadResult Read, DialogueAudioReport Report) Create(string root)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "Dialogue", "scene.sbt");
        var read = ReadTable();
        var report = DialogueAudioResolver.Resolve(root, path, read.Sha256, read.Table,
        [
            Candidate(root, "VO/scene/sceneaaa.sbv", 'a', 48),
            Candidate(root, "VO/SCENE/SCENEAAA.SBV", 'b', 50),
            Candidate(root, "VO/scene/sceneaac.sbv", 'c', 52)
        ], TestContext.Current.CancellationToken);
        var presentation = new ScriptsPresentation(GamScriptCatalog.Load(root, TestContext.Current.CancellationToken),
            [new(path, "scene", read.Table)], new object(), 1);
        return (presentation, read, report);
    }

    /// <summary>Creates an original-path candidate for the resolver without conflating case-colliding filenames on Windows.</summary>
    /// <param name="root">The enclosing fixture source.</param><param name="relative">Exact case-preserved source-relative identity.</param>
    /// <param name="digest">A distinct repeated hexadecimal digit for the retained digest.</param><param name="length">Declared source bytes.</param>
    /// <returns>The original candidate metadata consumed by existing resolution.</returns>
    private static DialogueAudioCandidate Candidate(string root, string relative, char digest, int length) =>
        new(new AudioRef
        {
            Origin = AudioOrigin.LooseFile,
            SourcePath = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)),
            RelativePath = relative,
            Name = Path.GetFileName(relative),
            Length = length
        }, new string(digest, 64));

    /// <summary>Decodes and hashes an independently authored original XOR table through the production reader.</summary>
    /// <returns>Five source rows with exact original indices, including one unsupported numeric conversation field.</returns>
    private static ScriptTableReadResult ReadTable()
    {
        string[] lines = ["Scene\tConver.\tThread\tNest\tSpeaker\tLine", "scene\ta\ta\ta\tSpeaker\tfirst",
            "scene\ta\ta\ta\tSpeaker\tconflicting text", "scene\ta\ta\tb\tSpeaker\tmissing",
            "scene\t1\ta\ta\tSpeaker\tunverified", "scene\ta\ta\tc\tSpeaker\t  Exact text  "];
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)lines.Length);
            foreach (var line in lines)
            {
                var encoded = Encoding.ASCII.GetBytes(line + "\n");
                writer.Write((ushort)encoded.Length);
                foreach (var value in encoded) writer.Write((byte)(value ^ 0x30));
            }
        }
        stream.Position = 0;
        return ScriptTableFile.ReadWithHash(stream, "scene.sbt", TestContext.Current.CancellationToken);
    }
}
