namespace AweMultitool.Core.Formats.Granny;

/// <summary>One section of a Granny file — its own tag table and record tree.</summary>
public sealed class GrannySection
{
    public required uint Tag { get; init; }

    public required IReadOnlyList<GrannyRecord> Records { get; init; }

    /// <summary>Every record with a given <see cref="GrannyRecord.Code" />, in file order.</summary>
    public IEnumerable<GrannyRecord> OfCode(int code)
    {
        return Records.Where(record => record.Code == code);
    }

    /// <summary>The first record with a code, or <see langword="null" />.</summary>
    public GrannyRecord? FirstOfCode(int code)
    {
        return Records.FirstOrDefault(record => record.Code == code);
    }

    /// <summary>
    ///     The subtree owned by the record at <paramref name="index" /> — the next
    ///     <see cref="GrannyRecord.DescendantCount" /> records, which is how the meshes are told apart.
    /// </summary>
    public IEnumerable<GrannyRecord> Subtree(int index)
    {
        var count = Records[index].DescendantCount;
        for (var i = index + 1; i <= index + count && i < Records.Count; i++)
        {
            yield return Records[i];
        }
    }
}