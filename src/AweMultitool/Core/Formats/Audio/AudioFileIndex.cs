namespace AweMultitool.Core.Formats.Audio;

/// <summary>Finds container and standalone-audio candidates without trusting extension as format.</summary>
internal static class AudioFileIndex
{
    private static readonly string[] Extensions = [".omt", ".sbv", ".wav"];

    /// <summary>
    ///     Enumerates candidates deterministically and case-insensitively. The extension only limits
    ///     what is worth opening; callers still identify RIFF WAVE and OMT from their magic bytes.
    /// </summary>
    public static IEnumerable<string> Enumerate(
        string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Directory.Exists(root) ? Walk(root, cancellationToken) : [];
    }

    private static IEnumerable<string> Walk(string root, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();

            string[] files;
            try
            {
                files = Directory.GetFiles(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                files = [];
            }

            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }

            string[] children;
            try
            {
                children = Directory.GetDirectories(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            Array.Sort(children, StringComparer.OrdinalIgnoreCase);
            for (var index = children.Length - 1; index >= 0; index--)
            {
                pending.Push(children[index]);
            }
        }
    }
}