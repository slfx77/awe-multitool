using AweMultitool.Core.Formats.Script;

namespace AweMultitool.Core.Operations;

/// <summary>Captures an ordered merged-table output plan or deferred producer independently of the current browser selection.</summary>
internal sealed class ScriptTableTsvRequest
{
    private readonly Func<CancellationToken, IEnumerable<(ScriptTable Table, string RelativePath)>>? _producer;

    /// <summary>Copies table identities and relative source names without copying or formatting parsed line payloads.</summary>
    /// <param name="tables">Ordered decoded tables borrowed unchanged until the write finishes; duplicate names remain distinct.</param>
    /// <param name="outputPath">The exact destination for the single merged TSV file.</param>
    /// <param name="overwrite">Whether completed output may replace an existing destination.</param>
    /// <exception cref="ArgumentException">The destination is empty or an input has a null table or relative name.</exception>
    public ScriptTableTsvRequest(IEnumerable<(ScriptTable Table, string RelativePath)> tables,
        string outputPath, bool overwrite = true)
    {
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentException.ThrowIfNullOrEmpty(outputPath);
        var captured = tables.ToArray();
        foreach (var (table, relativePath) in captured)
        {
            if (table is null || relativePath is null)
                throw new ArgumentException("Every TSV input requires a table and a relative source name.", nameof(tables));
        }
        Tables = Array.AsReadOnly(captured);
        OutputPath = outputPath;
        Overwrite = overwrite;
    }

    /// <summary>Captures a table producer without invoking or enumerating it.</summary>
    /// <param name="producer">Invoked once per execution after staging begins; each yielded table remains unchanged until the next request.</param>
    /// <param name="outputPath">The exact destination, retaining existing bytes when table production fails.</param>
    /// <param name="overwrite">Whether successfully completed output may replace an existing destination.</param>
    private ScriptTableTsvRequest(Func<CancellationToken, IEnumerable<(ScriptTable Table, string RelativePath)>> producer,
        string outputPath, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentException.ThrowIfNullOrEmpty(outputPath);
        _producer = producer;
        OutputPath = outputPath;
        Overwrite = overwrite;
    }

    /// <summary>Defers source reads and independent per-table effects until the operation requests each table.</summary>
    /// <param name="producer">The ordered bounded producer, invoked on the operation worker once per execution; its enumerator is disposed on failure or cancellation.</param>
    /// <param name="outputPath">The exact merged output path.</param>
    /// <param name="overwrite">Whether successfully staged output may replace an existing destination.</param>
    /// <returns>A retained factory without a copied table collection or formatted payload.</returns>
    /// <remarks>The caller retains captured source owners through completion. A producer can publish independent files;
    /// those files survive later merged-output failure. Factories must not update native controls directly.</remarks>
    public static ScriptTableTsvRequest FromProducer(
        Func<CancellationToken, IEnumerable<(ScriptTable Table, string RelativePath)>> producer,
        string outputPath, bool overwrite = true) => new(producer, outputPath, overwrite);

    /// <summary>The copied GUI plan, or null for a deferred producer; borrowed parsed lines remain unchanged during execution.</summary>
    public IReadOnlyList<(ScriptTable Table, string RelativePath)>? Tables { get; }

    /// <summary>The exact destination, unrelated to later source or folder-picker changes.</summary>
    public string OutputPath { get; }

    /// <summary>Whether atomic publication may replace an existing output after all rows finish.</summary>
    public bool Overwrite { get; }

    /// <summary>Enumerates one input at a time, invoking a deferred producer only when the staged serializer requests rows.</summary>
    /// <param name="cancellationToken">Checked before invoking the producer and between yielded tables.</param>
    /// <returns>Ordered borrowed tables with exact source names, without retaining prior tables.</returns>
    /// <exception cref="InvalidDataException">A producer returns no enumeration or yields an incomplete source identity.</exception>
    internal IEnumerable<(ScriptTable Table, string RelativePath)> EnumerateTables(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tables = _producer is null ? Tables! : _producer(cancellationToken)
            ?? throw new InvalidDataException("The TSV table producer returned no enumeration.");
        foreach (var item in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Table is null || item.RelativePath is null)
                throw new InvalidDataException("Every TSV input requires a table and a relative source name.");
            yield return item;
        }
    }
}
