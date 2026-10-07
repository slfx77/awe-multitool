using System.Globalization;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool.Core.Presentation.Scripts;

/// <summary>Adapts the accepted scripting catalog to shared details while retaining exact file and row identities.</summary>
/// <remarks>Parsing and reference resolution remain in the existing catalog. This mapping owns no source or navigation state.</remarks>
internal sealed class ScriptsPresentation
{
    private static readonly object ScriptGranularity = new();
    private readonly GamScriptCatalog _catalog;
    private readonly Dictionary<GamScriptLevel, int> _levels = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ScriptTable, (int Offset, ScriptTablePresentationSource Source)> _tables =
        new(ReferenceEqualityComparer.Instance);
    private readonly (GamScriptLevel? Level, int Index)[] _occurrences;

    /// <summary>Maps each file followed by all its authored rows once for one accepted source snapshot.</summary>
    /// <param name="catalog">The immutable accepted level catalog.</param>
    /// <param name="tables">Parsed tables in their original file order.</param>
    /// <param name="sourceIdentity">The borrowed browser snapshot identity.</param>
    /// <param name="generation">The snapshot generation.</param>
    internal ScriptsPresentation(GamScriptCatalog catalog, IEnumerable<ScriptTablePresentationSource> tables,
        object sourceIdentity, long generation)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(tables);
        _catalog = catalog;
        var occurrences = new List<(GamScriptLevel? Level, int Index)>();
        foreach (var level in catalog.Levels)
        {
            _levels.Add(level, occurrences.Count);
            occurrences.Add((level, -1));
            for (var index = 0; index < level.Level.Objects.Count; index++) occurrences.Add((level, index));
        }
        foreach (var source in tables)
        {
            _tables.Add(source.Table, (occurrences.Count, source));
            occurrences.Add((null, -1));
            for (var index = 0; index < source.Table.Lines.Count; index++) occurrences.Add((null, index));
        }
        _occurrences = occurrences.ToArray();
        Domain = new InspectionDomain(sourceIdentity, generation, catalog, this, ScriptGranularity, _occurrences.Length);
    }

    /// <summary>Gets the exact source/catalog/file/row mapping used by every detail and navigable reference.</summary>
    internal InspectionDomain Domain { get; }

    /// <summary>Resolves a current-domain level or entity occurrence for the existing JumpTo/Back owner.</summary>
    /// <param name="target">The clicked shared reference.</param>
    /// <param name="level">The original level when resolved.</param>
    /// <param name="index">Its original entity index, or -1 for a level summary.</param>
    /// <returns>False for another generation, mapping or a non-level occurrence.</returns>
    internal bool TryResolveLevel(InspectionTarget target, out GamScriptLevel? level, out int index)
    {
        ArgumentNullException.ThrowIfNull(target);
        level = null;
        index = -1;
        if (!ReferenceEquals(target.Domain, Domain) || (uint)target.OccurrenceIndex >= (uint)_occurrences.Length) return false;
        (level, index) = _occurrences[target.OccurrenceIndex];
        return level is not null;
    }

    /// <summary>Preserves the selected level's name, ID, object/link counts and wiring guidance.</summary>
    /// <param name="level">An exact level from the accepted catalog.</param>
    /// <returns>A localized immutable detail document with invariant source data.</returns>
    internal StructuredDocument Level(GamScriptLevel level) => new(Domain, DocumentText.Raw(level.FileName),
        target: LevelTarget(level, -1), caption: DocumentText.Resource("Scripts.Details.LevelCaption", level.Level.LevelId),
        facts:
        [
            Fact("Fact.Objects", DocumentText.Resource("Scripts.Details.Count", level.Level.Objects.Count)),
            Fact("Fact.Links", DocumentText.Resource("Scripts.Details.Count",
                _catalog.Links.Count(link => ReferenceEquals(link.SourceLevel, level))))
        ], note: DocumentText.Resource("Scripts.Details.LevelNote"));

    /// <summary>Preserves authored property order, checksum evidence, all outgoing classes and incoming references.</summary>
    /// <param name="level">The original catalog level.</param>
    /// <param name="index">The original entity index, independent of filtering.</param>
    /// <returns>Details and exact occurrence references without changing catalog resolution precedence.</returns>
    internal StructuredDocument Object(GamScriptLevel level, int index)
    {
        var target = LevelTarget(level, index);
        var entity = level.Level.Objects[index];
        var registeredClass = GamClassTable.ForFile(level.Path).Find(entity.ClassCode)?.Class;
        var links = new List<DocumentReference>();
        if (LevelLink(level, entity) is { } door) links.Add(door);
        links.AddRange(_catalog.OutgoingFrom(level, index).Select(Outgoing));
        var properties = entity.Properties.Select(property => new DocumentProperty(
            DocumentText.Raw(property.Name), DocumentText.Raw(property.Display()))).ToList();
        var checksum = "0x" + entity.Checksum.ToString("X8", CultureInfo.InvariantCulture);
        properties.Add(Fact("Fact.Checksum", entity.IsChecksumValid ? DocumentText.Raw(checksum) :
            DocumentText.Resource("Scripts.Details.ChecksumInvalid", checksum)));
        return new StructuredDocument(Domain, DocumentText.Raw(entity.Tag), target,
            caption: DocumentText.Resource("Scripts.Details.ObjectCaption", entity.ClassCode,
                registeredClass is null ? DocumentText.Resource("Scripts.Details.Unregistered") : DocumentText.Raw(registeredClass),
                index, level.FileName), links: links,
            incoming: _catalog.IncomingTo(level, index).Select(link => Incoming(level, link)).ToArray(),
            properties: properties);
    }

    /// <summary>Preserves decoded table text exactly, including empty-table guidance and file/line metadata.</summary>
    /// <param name="table">The original parsed table occurrence.</param>
    /// <returns>The selected table's immutable details.</returns>
    internal StructuredDocument Table(ScriptTable table)
    {
        var (offset, source) = _tables[table];
        return new StructuredDocument(Domain, DocumentText.Raw(source.DisplayName), new InspectionTarget(Domain, offset),
            caption: DocumentText.Resource(table.Kind == ScriptTableKind.Dialogue
                ? "Scripts.Details.DialogueTable" : "Scripts.Details.ScriptTable"),
            facts:
            [
                Fact("Fact.File", DocumentText.Raw(Path.GetFileName(source.Path))),
                Fact("Fact.Lines", DocumentText.Resource("Scripts.Details.Count", table.Lines.Count))
            ], text: table.IsEmpty ? null : DocumentText.Raw(table.ToText()),
            note: table.IsEmpty ? DocumentText.Resource("Scripts.Details.EmptyTable") : null);
    }

    /// <summary>Preserves one authored line's index, exact decoded text, declared byte count and tab-separated fields.</summary>
    /// <param name="table">The original parsed table.</param>
    /// <param name="line">An exact line object belonging to that table.</param>
    /// <returns>Details whose identity uses file order rather than display text or the authored index alone.</returns>
    /// <exception cref="ArgumentException">The line does not belong to this table.</exception>
    internal StructuredDocument Line(ScriptTable table, ScriptLine line)
    {
        var (offset, source) = _tables[table];
        var ordinal = -1;
        for (var index = 0; index < table.Lines.Count; index++)
        {
            if (!ReferenceEquals(table.Lines[index], line)) continue;
            ordinal = index;
            break;
        }
        if (ordinal < 0) throw new ArgumentException("The line does not belong to the selected table.", nameof(line));
        return new StructuredDocument(Domain, DocumentText.Resource("Common.Line", line.Index),
            new InspectionTarget(Domain, offset + ordinal + 1), caption: DocumentText.Raw(source.DisplayName),
            facts:
            [
                Fact("Fact.Text", DocumentText.Raw(line.Text)),
                Fact("Fact.Bytes", DocumentText.Resource("Scripts.Details.Count", line.ByteCount))
            ], properties: line.Fields.Count <= 1 ? [] : line.Fields.Select((field, index) =>
                new DocumentProperty(DocumentText.Resource("Scripts.Details.Field", index), DocumentText.Raw(field))).ToArray());
    }

    /// <summary>Adds previously resolved voice evidence only for the exact selected table identity and original source line.</summary>
    /// <param name="table">The original parsed table owned by this presentation.</param>
    /// <param name="line">The exact line occurrence selected independently of visible ordering.</param>
    /// <param name="report">The resolver's retained report, including its original path and raw-byte digest.</param>
    /// <param name="tableSha256">The digest captured when the selected table was parsed.</param>
    /// <returns>The same line domain, target and raw fields with descriptive resolution sections.</returns>
    /// <exception cref="ArgumentNullException">The report or selected-table digest is null.</exception>
    /// <exception cref="ArgumentException">The line is foreign, the table identity differs or the report has no unique source-line row.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The complete document exceeds the shared row budget.</exception>
    internal StructuredDocument Line(ScriptTable table, ScriptLine line, DialogueAudioReport report, string tableSha256)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(tableSha256);
        var document = Line(table, line);
        var source = _tables[table].Source;
        var reportedPath = Path.GetFullPath(Path.Combine(report.SourceRoot, report.TablePath));
        if (!string.Equals(Path.GetFullPath(source.Path), reportedPath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
            !string.Equals(tableSha256, report.TableSha256, StringComparison.Ordinal))
            throw new ArgumentException("The dialogue report does not identify the selected table bytes.", nameof(report));
        DialogueAudioBinding? binding = null;
        foreach (var row in report.Rows)
        {
            if (row.LineIndex != line.Index) continue;
            if (binding is not null)
                throw new ArgumentException("The report does not contain a unique source-line occurrence.", nameof(report));
            binding = row;
        }
        if (binding is null)
            throw new ArgumentException("The selected line does not belong to this dialogue report.", nameof(report));
        return DialogueAudioPresentation.AddTo(document, report, binding);
    }

    /// <summary>Creates an exact level or object reference, rejecting indices outside the original file.</summary>
    /// <param name="level">An accepted catalog level.</param>
    /// <param name="index">Original entity index, or -1 for the file.</param>
    /// <returns>A stable occurrence within this source and catalog.</returns>
    internal InspectionTarget LevelTarget(GamScriptLevel level, int index)
    {
        if (index < -1 || index >= level.Level.Objects.Count) throw new ArgumentOutOfRangeException(nameof(index));
        return new InspectionTarget(Domain, _levels[level] + index + 1);
    }

    /// <summary>Preserves door-level links, self-level annotations and engine keywords without inventing targets.</summary>
    /// <param name="level">The source level used for the existing nearest-directory preference.</param>
    /// <param name="entity">The original object whose LevelName may name a destination.</param>
    /// <returns>A door reference or annotation, or null for an excluded sentinel.</returns>
    private DocumentReference? LevelLink(GamScriptLevel level, GamObject entity)
    {
        var name = entity.GetText("LevelName");
        if (GamScriptCatalog.IsSentinel(name)) return null;
        if (_catalog.FindLevel(name, level) is not { } destination)
            return new DocumentReference(DocumentText.Resource("Scripts.Details.LevelLink", name), null);
        return ReferenceEquals(destination, level)
            ? new DocumentReference(DocumentText.Resource("Scripts.Details.SelfLevelLink", destination.FileName), null)
            : new DocumentReference(DocumentText.Resource("Scripts.Details.LevelLink", destination.FileName), LevelTarget(destination, -1));
    }

    /// <summary>Retains each resolved, code-spawned, suspected-keyword or missing reference and ambiguity hint.</summary>
    /// <param name="link">The catalog's existing resolution result.</param>
    /// <returns>A localized label with an exact target only when an authored entity exists.</returns>
    private DocumentReference Outgoing(GamScriptLink link) => link.Kind switch
    {
        GamScriptTargetKind.Entity => new DocumentReference(DocumentText.Resource("Scripts.Details.Outgoing",
            link.Property, link.Target!.Tag,
            link.IsCrossLevel ? DocumentText.Resource("Scripts.Details.CrossLevel", link.TargetLevel!.Stem) : DocumentText.Raw(""),
            link.OtherCandidateLevels > 0 ? DocumentText.Resource("Scripts.Details.OtherLevels", link.OtherCandidateLevels) : DocumentText.Raw("")),
            LevelTarget(link.TargetLevel!, link.TargetIndex)),
        GamScriptTargetKind.CodeSpawned => new DocumentReference(DocumentText.Resource("Scripts.Details.CodeSpawned",
            link.Property, link.TargetTag, link.CodeSpawnedClass), null),
        GamScriptTargetKind.Keyword => new DocumentReference(DocumentText.Resource("Scripts.Details.Keyword",
            link.Property, link.TargetTag), null),
        _ => new DocumentReference(DocumentText.Resource("Scripts.Details.Missing", link.Property, link.TargetTag), null)
    };

    /// <summary>Preserves an incoming link's authored source and optional cross-level suffix.</summary>
    /// <param name="current">The level currently described.</param>
    /// <param name="link">The original source reference.</param>
    /// <returns>A link navigable through the application's existing history owner.</returns>
    private DocumentReference Incoming(GamScriptLevel current, GamScriptLink link) => new(
        DocumentText.Resource("Scripts.Details.Incoming", link.Source.Tag, link.Property,
            ReferenceEquals(link.SourceLevel, current) ? DocumentText.Raw("") :
                DocumentText.Resource("Scripts.Details.CrossLevel", link.SourceLevel.Stem)),
        LevelTarget(link.SourceLevel, link.SourceIndex));

    /// <summary>Pairs a localized existing fact name with an invariant or deferred localized value.</summary>
    /// <param name="nameKey">The application fact resource key.</param>
    /// <param name="value">The source data or deferred localized display value.</param>
    /// <returns>A shared immutable property row.</returns>
    private static DocumentProperty Fact(string nameKey, DocumentText value) => new(DocumentText.Resource(nameKey), value);
}
