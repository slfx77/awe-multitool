using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool.Core.Operations;

/// <summary>Retains one parsed generation-4 document and its exact metadata-export destination.</summary>
internal sealed class EntityRecordExportRequest
{
    /// <summary>Captures a level for its established text table or structured JSON representation.</summary>
    /// <param name="level">The borrowed document, unchanged until execution completes.</param>
    /// <param name="destination">The exact output path, independent of the current browser source.</param>
    /// <param name="asJson">Whether to write JSON instead of the decoded text table.</param>
    public EntityRecordExportRequest(LevelDocument level, string destination, bool asJson = false)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentException.ThrowIfNullOrEmpty(destination);
        Level = level;
        Destination = destination;
        AsJson = asJson;
    }

    /// <summary>Captures the resolved class-description keys in their original enumeration order.</summary>
    /// <param name="definition">The borrowed parsed definition, unchanged until execution completes.</param>
    /// <param name="destination">The exact decoded-text destination.</param>
    public EntityRecordExportRequest(DefFile definition, string destination)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrEmpty(destination);
        Definition = definition;
        Destination = destination;
    }

    /// <summary>Captures the decoded script's original lines for text export.</summary>
    /// <param name="script">The borrowed parsed script, unchanged until execution completes.</param>
    /// <param name="destination">The exact decoded-text destination.</param>
    public EntityRecordExportRequest(Gen4ScriptFile script, string destination)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentException.ThrowIfNullOrEmpty(destination);
        Script = script;
        Destination = destination;
    }

    public LevelDocument? Level { get; }
    public DefFile? Definition { get; }
    public Gen4ScriptFile? Script { get; }
    public string Destination { get; }
    public bool AsJson { get; }
}
