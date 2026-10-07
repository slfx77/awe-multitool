using System.Globalization;
using AweMultitool.Core.Formats.Script;
using Slfx77.Multitool.Core.Documents;

namespace AweMultitool.Core.Presentation.Scripts;

/// <summary>Copies admitted dialogue-resolution evidence into an existing line document without owning playback or navigation.</summary>
internal static class DialogueAudioPresentation
{
    private const string Prefix = "Scripts.Dialogue.Evidence.";

    /// <summary>Appends source facts and every candidate in resolver order while retaining the original document identity and content.</summary>
    /// <param name="document">The selected line document from its current Scripts presentation.</param>
    /// <param name="report">The report admitted against the selected table's path and digest.</param>
    /// <param name="binding">The exact row object from that report, never a label-based substitute.</param>
    /// <returns>A bounded immutable document; candidate paths are facts, not playable or navigable targets.</returns>
    /// <exception cref="ArgumentNullException">An input is null.</exception>
    /// <exception cref="ArgumentException">The binding is not an original row in this report.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The complete evidence exceeds the shared document row budget.</exception>
    internal static StructuredDocument AddTo(StructuredDocument document, DialogueAudioReport report,
        DialogueAudioBinding binding)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(binding);
        if (!report.Rows.Any(row => ReferenceEquals(row, binding)))
            throw new ArgumentException("The dialogue binding does not belong to the admitted report.", nameof(binding));
        DocumentProperty[] summary =
        [
            new(DocumentText.Resource(Prefix + "Status"), DocumentText.Resource(Prefix + "Status." + binding.Status)),
            new(DocumentText.Resource(Prefix + "CandidateCount"), DocumentText.Resource(Prefix + "Count", binding.Candidates.Count))
        ];
        return new StructuredDocument(document.Domain, document.Title, document.Target, document.Caption,
            document.Facts.Concat(summary), document.Links, document.Incoming, document.Properties, document.Text, document.Note,
            document.Sections.Concat(Sections(report, binding)));
    }

    /// <summary>Produces bounded copied properties lazily so the shared document enforces its aggregate row limit.</summary>
    /// <param name="report">The original report identity.</param>
    /// <param name="binding">Its exact selected row and complete candidate list.</param>
    /// <returns>Resolution facts followed by one section per candidate, without reordering or collapsing duplicates.</returns>
    private static IEnumerable<DocumentSection> Sections(DialogueAudioReport report, DialogueAudioBinding binding)
    {
        yield return new DocumentSection(DocumentText.Resource(Prefix + "Title"),
        [
            Row("Reason", binding.Reason), Row("Profile", report.Profile), Row("SourceRoot", report.SourceRoot),
            Row("TablePath", report.TablePath), Row("TableHash", report.TableSha256), Row("RowId", binding.Id),
            Row("LineIndex", binding.LineIndex.ToString(CultureInfo.InvariantCulture)),
            new(DocumentText.Resource(Prefix + "ExpectedPath"), binding.ExpectedPath is { } path
                ? DocumentText.Raw(path) : DocumentText.Resource(Prefix + "NoExpectedPath"))
        ]);
        for (var index = 0; index < binding.Candidates.Count; index++)
        {
            var candidate = binding.Candidates[index];
            yield return new DocumentSection(DocumentText.Resource(Prefix + "Candidate", index + 1),
            [
                Row("OriginalPath", candidate.Audio.RelativePath), Row("SourcePath", candidate.Audio.SourcePath),
                Row("Hash", candidate.Sha256),
                Row("Bytes", candidate.Audio.Length.ToString(CultureInfo.InvariantCulture)),
                Row("Origin", candidate.Audio.Origin.ToString())
            ]);
        }
    }

    /// <summary>Localizes a field label while preserving its original machine or source value exactly.</summary>
    /// <param name="key">The evidence label suffix.</param>
    /// <param name="value">Unmodified resolver evidence, including case and separators.</param>
    /// <returns>An immutable raw-value property.</returns>
    private static DocumentProperty Row(string key, string value) =>
        new(DocumentText.Resource(Prefix + key), DocumentText.Raw(value));
}
