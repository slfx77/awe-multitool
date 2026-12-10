using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Script;
using Slfx77.Multitool.Core.Dialogue;
using Slfx77.Multitool.Core.Records;

namespace AweMultitool.Core.Presentation.Dialogue;

internal sealed record AweDialogueLabels(string Table, string Scene, string Speaker, string Fields, string Unnamed);

internal sealed record AweDialogueLineSource(ScriptTableSource Table, int Index)
{
    internal bool SupportsVoice => DialogueAudioResolver.SupportsPath(Table.Path);
}

/// <summary>Projects headed original tables into conversations while retaining each line's source identity for playback.</summary>
internal sealed class AweDialogueCatalog
{
    private static readonly string[] ConditionColumns = ["Condition", "Prevent", "Povent", "Repeat"];
    private readonly Dictionary<ConversationKey, AweDialogueLineSource> _sourceLines;

    private AweDialogueCatalog(ConversationDocument document, Dictionary<ConversationKey, AweDialogueLineSource> sourceLines)
    {
        Document = document;
        _sourceLines = sourceLines;
    }

    internal ConversationDocument Document { get; }

    internal AweDialogueLineSource? FindSource(ConversationKey key) => _sourceLines.GetValueOrDefault(key);

    internal static AweDialogueCatalog Build(string root, string title, IReadOnlyList<ScriptTableSource> tables,
        AweDialogueLabels labels, CancellationToken token)
    {
        var sourceLines = new Dictionary<ConversationKey, AweDialogueLineSource>();
        var origins = new List<string>();
        var files = new List<ConversationAnchor>();
        var topics = new List<ConversationTopic>();
        var speakers = new Dictionary<string, ConversationSpeaker>(StringComparer.Ordinal);
        foreach (var source in tables)
        {
            token.ThrowIfCancellationRequested();
            if (source.Table.Kind != ScriptTableKind.Dialogue) continue;

            var path = Path.GetRelativePath(root, source.Path);
            var columns = DialogueTable.ReadColumns(source.Table, token);
            var sceneColumn = DialogueTable.IndexOf(columns, "Scene");
            var conversationColumn = DialogueTable.IndexOf(columns, "Conver.");
            var speakerColumn = DialogueTable.IndexOf(columns, "Speaker");
            var lineColumn = DialogueTable.IndexOf(columns, "Line");
            var checks = ConditionColumns.Select(name => DialogueTable.IndexOf(columns, name))
                .Where(static column => column >= 0).Order().ToArray();
            var scenes = new List<ConversationAnchor>();
            foreach (var scene in source.Table.Lines.Skip(1).GroupBy(line => ReadField(line, sceneColumn)))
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
                        var speakerRef = string.IsNullOrWhiteSpace(speaker) ? null : GetSpeaker(speaker, speakers, labels);
                        var fields = columns.Select((column, index) => new RecordField(column, ReadField(original, index)))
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
                            Origin = new ConversationOrigin(path) { Row = original.Index }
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
                Origin = new ConversationOrigin(path)
            });
            origins.Add(path);
        }

        var document = new ConversationDocument(new ConversationKey(root), title,
            new ConversationSource(ConversationSourceKind.Folder, root) { Origins = origins })
        {
            Anchors = files,
            Topics = topics,
            Speakers = speakers.Values.ToArray(),
            BrowseLabels = new ConversationBrowseLabels(labels.Table, labels.Speaker)
        };
        return new AweDialogueCatalog(document, sourceLines);
    }

    private static ConversationSpeakerRef GetSpeaker(string code, Dictionary<string, ConversationSpeaker> speakers,
        AweDialogueLabels labels)
    {
        if (!speakers.TryGetValue(code, out var speaker))
        {
            speaker = new ConversationSpeaker(new ConversationKey($"speaker:{speakers.Count}"), code, labels.Speaker)
            {
                Code = code
            };
            speakers.Add(code, speaker);
        }

        return new ConversationSpeakerRef(code, code, speaker.Key);
    }

    private static string Named(string value, string unnamed) => string.IsNullOrWhiteSpace(value) ? unnamed : value;

    private static string ReadField(ScriptLine line, int column) =>
        column >= 0 && column < line.Fields.Count ? line.Fields[column] : "";
}
