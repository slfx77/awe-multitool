using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Formats.Script;
using Slfx77.Multitool.Core.Dialogue;
using Slfx77.Multitool.Core.Records;

namespace AweMultitool.Core.Presentation.Dialogue;

internal sealed record AweDialogueLabels(string Table, string Scene, string Speaker, string Fields, string Unnamed);

internal sealed record AweDialogueLineSource(ScriptTableSource Table, int Index)
{
    internal bool SupportsVoice => Table.ArchiveEntry is null && DialogueAudioResolver.SupportsPath(Table.Path);
}

/// <summary>Projects original tables into conversations while retaining each line's source identity.</summary>
internal sealed class AweDialogueCatalog
{
    private static readonly string[] ConditionColumns = ["Condition", "Prevent", "Povent", "Repeat"];
    private static readonly string[] EmployeeOfTheMonthColumns =
        ["Scene", "Conver.", "Thread", "Nest", "Speaker", "Listener", "Line", "Repeat", "Condition", "Prevent", "Povent"];
    private readonly Dictionary<ConversationKey, AweDialogueLineSource> _sourceLines;

    private AweDialogueCatalog(ConversationDocument document, Dictionary<ConversationKey, AweDialogueLineSource> sourceLines)
    {
        Document = document;
        _sourceLines = sourceLines;
    }

    internal ConversationDocument Document { get; }

    internal AweDialogueLineSource? FindSource(ConversationKey key) => _sourceLines.GetValueOrDefault(key);

    internal static bool HasDialogue(ScriptBrowserCatalogResult catalog) =>
        catalog.PlainTextDialogue.Any(HasAuthoredLines) || catalog.Tables.Any(HasAuthoredLines);

    internal static bool HasAuthoredLines(ScriptTableSource source) =>
        source.Table.Kind == ScriptTableKind.Dialogue ? source.Table.Lines.Count > 1 : IsEmployeeOfTheMonthTable(source);

    private static bool IsEmployeeOfTheMonthTable(ScriptTableSource source) =>
        string.Equals(Path.GetExtension(source.Path), ".sb2", StringComparison.OrdinalIgnoreCase) &&
        source.Table.Lines is [var first, ..] && first.Fields.Count >= EmployeeOfTheMonthColumns.Length &&
        first.Fields[0].Length == 3 && first.Fields[0].All(char.IsAsciiDigit) &&
        first.Fields[1].Length != 0 && first.Fields[2].Length != 0 && first.Fields[3].Length != 0;

    internal static AweDialogueCatalog Build(string root, string title, IEnumerable<ScriptTableSource> tables,
        AweDialogueLabels labels, CancellationToken token, ConversationSourceKind sourceKind = ConversationSourceKind.Folder)
    {
        var sourceLines = new Dictionary<ConversationKey, AweDialogueLineSource>();
        var origins = new List<string>();
        var files = new List<ConversationAnchor>();
        var topics = new List<ConversationTopic>();
        var speakers = new Dictionary<(string Code, string Name), ConversationSpeaker>();
        var cast = new SceneCastCatalog(root);
        foreach (var source in tables)
        {
            token.ThrowIfCancellationRequested();
            if (!HasAuthoredLines(source)) continue;

            var path = source.ArchiveEntry is null ? Path.GetRelativePath(root, source.Path) : source.Path;
            var origin = new ConversationOrigin(path, stringId: source.ArchiveEntry?.Path)
            {
                Module = source.ArchiveEntry is null ? null : root
            };
            var castNames = source.ArchiveEntry is null ? cast.NamesForTable(source.Path, token) : null;
            var headed = source.Table.Kind == ScriptTableKind.Dialogue;
            var columns = headed ? DialogueTable.ReadColumns(source.Table, token) : EmployeeOfTheMonthColumns;
            var skip = headed ? 1 : 0;
            var sceneColumn = DialogueTable.IndexOf(columns, "Scene");
            var conversationColumn = DialogueTable.IndexOf(columns, "Conver.");
            var speakerColumn = DialogueTable.IndexOf(columns, "Speaker");
            var lineColumn = DialogueTable.IndexOf(columns, "Line");
            var checks = ConditionColumns.Select(name => DialogueTable.IndexOf(columns, name))
                .Where(static column => column >= 0).Order().ToArray();
            var scenes = new List<ConversationAnchor>();
            foreach (var scene in source.Table.Lines.Skip(skip).GroupBy(line => ReadField(line, sceneColumn)))
            {
                token.ThrowIfCancellationRequested();
                var sceneKey = new ConversationKey($"scene:{origins.Count}:{scenes.Count}");
                var sceneTopics = new List<ConversationKey>();
                foreach (var conversation in scene.GroupBy(line => ReadField(line, conversationColumn)))
                {
                    var topicKey = new ConversationKey($"topic:{topics.Count}");
                    var lines = new List<ConversationLine>();
                    foreach (var original in conversation)
                    {
                        token.ThrowIfCancellationRequested();
                        var key = new ConversationKey($"line:{origins.Count}:{original.Index}");
                        sourceLines.Add(key, new AweDialogueLineSource(source, original.Index));
                        var speaker = ReadField(original, speakerColumn);
                        var speakerRef = string.IsNullOrWhiteSpace(speaker) ? null : GetSpeaker(speaker,
                            castNames?.GetValueOrDefault(speaker) ?? speaker, speakers, labels);
                        var fields = Enumerable.Range(0, Math.Max(original.Fields.Count, columns.Count))
                            .Select(index => new RecordField(index < columns.Count ? columns[index]
                                : (index + 1).ToString(CultureInfo.InvariantCulture), ReadField(original, index)))
                            .ToArray();
                        var conditions = checks.Where(column => !string.IsNullOrWhiteSpace(ReadField(original, column)))
                            .Select(column => new ConversationCondition(ConversationConditionKind.Unread,
                                [new ConversationPhrase($"{columns[column]}: {ReadField(original, column)}")])
                            {
                                Label = columns[column]
                            }).ToArray();
                        lines.Add(new ConversationLine(key, topicKey)
                        {
                            Anchor = sceneKey,
                            NumberText = original.Index.ToString(CultureInfo.InvariantCulture),
                            Speaker = speakerRef,
                            Parts = [new ConversationPart(1, ReadField(original, lineColumn))],
                            Conditions = conditions,
                            Sections = [new RecordSection(labels.Fields, fields)],
                            Origin = origin with { Row = original.Index }
                        });
                    }

                    topics.Add(new ConversationTopic(topicKey, Named(conversation.Key, labels.Unnamed))
                    {
                        Lines = lines
                    });
                    sceneTopics.Add(topicKey);
                }

                scenes.Add(new ConversationAnchor(sceneKey, Named(scene.Key, labels.Unnamed), labels.Scene)
                {
                    Topics = sceneTopics
                });
            }

            if (scenes.Count == 0) continue;
            files.Add(new ConversationAnchor(new ConversationKey($"table:{origins.Count}"), path, labels.Table)
            {
                Children = scenes,
                EditorId = source.ArchiveEntry?.Path,
                Origin = origin
            });
            origins.Add(path);
        }

        var document = new ConversationDocument(new ConversationKey(root), title,
            new ConversationSource(sourceKind, root) { Origins = origins })
        {
            Anchors = files,
            Topics = topics,
            Speakers = speakers.Values.ToArray(),
            BrowseLabels = new ConversationBrowseLabels(labels.Table, labels.Speaker)
        };
        return new AweDialogueCatalog(document, sourceLines);
    }

    private static ConversationSpeakerRef GetSpeaker(string code, string name,
        Dictionary<(string Code, string Name), ConversationSpeaker> speakers, AweDialogueLabels labels)
    {
        if (!speakers.TryGetValue((code, name), out var speaker))
        {
            speaker = new ConversationSpeaker(new ConversationKey($"speaker:{speakers.Count}"), name, labels.Speaker)
            {
                Code = code,
                Detail = name == code ? null : code
            };
            speakers.Add((code, name), speaker);
        }

        return new ConversationSpeakerRef(name, code, speaker.Key);
    }

    private static string Named(string value, string unnamed) => string.IsNullOrWhiteSpace(value) ? unnamed : value;

    private static string ReadField(ScriptLine line, int column) =>
        column >= 0 && column < line.Fields.Count ? line.Fields[column] : "";
}
