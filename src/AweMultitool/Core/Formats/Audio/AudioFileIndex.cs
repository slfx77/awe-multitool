using AweMultitool.Core.Media;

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
        return Directory.Exists(root) ? Walk(root, includeLooseMediaCandidates: false, cancellationToken) : [];
    }

    /// <summary>Includes the existing Files audio hints while retaining original directory order and cancellation.</summary>
    /// <param name="root">The source directory whose readable descendants are enumerated.</param>
    /// <param name="cancellationToken">Cancellation checked between directory reads and source occurrences.</param>
    /// <returns>Original WAVE/OMT candidates and additional loose audio hints, without probing codecs.</returns>
    public static IEnumerable<string> EnumerateSupportedAudio(string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Directory.Exists(root) ? Walk(root, includeLooseMediaCandidates: true, cancellationToken) : [];
    }

    private static IEnumerable<string> Walk(string root, bool includeLooseMediaCandidates, CancellationToken cancellationToken)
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
                if (Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase) ||
                    includeLooseMediaCandidates && AudioCandidateFormats.IsAudioPath(file))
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
