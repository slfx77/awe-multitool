using System.Globalization;

namespace AweMultitool.Core.Browsing;

/// <summary>Names only one browser viewer's staged payloads within the existing local asset directory.</summary>
internal sealed class ModelViewerPayloadNames
{
    private readonly string _prefix = "payload-" + Guid.NewGuid().ToString("N") + "-";

    /// <summary>Gets the narrow file search pattern for this instance's payload namespace.</summary>
    internal string SearchPattern => _prefix + "*.glb";

    /// <summary>Creates a canonical basename for a positive load generation owned by this viewer.</summary>
    /// <param name="generation">The viewer's monotonically increasing positive load identity.</param>
    /// <returns>A basename without any directory component.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The generation is not positive.</exception>
    internal string FileName(long generation)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(generation);
        return _prefix + generation.ToString(CultureInfo.InvariantCulture) + ".glb";
    }

    /// <summary>Recognizes only canonical basenames in this instance's exact namespace.</summary>
    /// <param name="fileName">An enumerated basename, never a path or wildcard.</param>
    /// <param name="generation">The positive generation on success, otherwise zero.</param>
    /// <returns>False for foreign owners, legacy names, malformed numbers and directory-qualified input.</returns>
    internal bool TryGetGeneration(string fileName, out long generation)
    {
        generation = 0;
        if (!fileName.StartsWith(_prefix, StringComparison.Ordinal) ||
            !fileName.EndsWith(".glb", StringComparison.Ordinal))
        {
            return false;
        }

        var number = fileName.AsSpan(_prefix.Length, fileName.Length - _prefix.Length - 4);
        if (!long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ||
            parsed <= 0 || !string.Equals(fileName, FileName(parsed), StringComparison.Ordinal))
        {
            return false;
        }

        generation = parsed;
        return true;
    }
}
