using System.Security.Cryptography;
using AweMultitool.Core.Formats.Audio;

namespace AweMultitool.Core.Formats.Script;

/// <summary>Resolves the scene-scoped SBT/VO layout observed in Lights, Camera, Pants! PC.</summary>
/// <remarks>Evidence and deliberately unsupported naming schemes: docs/formats/dialogue-audio-binding.md.</remarks>
public static class DialogueAudioResolver
{
    public const string Profile = "lcp-pc-scene-vo-v1";

    /// <summary>Reads one table and only its scene's original SBV candidates, with cancellation between files.</summary>
    /// <param name="tablePath">The original dialogue table whose exact encoded bytes establish its identity.</param>
    /// <param name="cancellationToken">Cancellation checked throughout table reading and original voice discovery.</param>
    /// <returns>The existing scene-relative dialogue report, bound to the raw-byte hashes read during discovery.</returns>
    public static DialogueAudioReport Load(string tablePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var full = Path.GetFullPath(tablePath);
        var parent = Path.GetDirectoryName(full)!;
        var root = Path.GetDirectoryName(parent) ?? parent;
        ScriptTableReadResult read;
        using (var source = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read,
                   bufferSize: 4096, FileOptions.SequentialScan))
        {
            read = ScriptTableFile.ReadWithHash(source, Path.GetFileName(full), cancellationToken);
        }
        var table = read.Table;
        var candidates = new List<DialogueAudioCandidate>();
        if (SupportsPath(full) && table.Kind == ScriptTableKind.Dialogue)
        {
            var hashBuffer = new byte[65536];
            Span<byte> header = stackalloc byte[12];
            var scene = Path.GetFileNameWithoutExtension(full);
            foreach (var voiceRoot in ChildDirectories(root, "VO"))
            {
                foreach (var sceneRoot in ChildDirectories(voiceRoot, scene))
                {
                    foreach (var file in Directory.EnumerateFiles(sceneRoot).Order(StringComparer.Ordinal))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!string.Equals(Path.GetExtension(file), ".sbv", StringComparison.OrdinalIgnoreCase) ||
                            (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
                        using var source = new FileStream(file, FileMode.Open, FileAccess.Read,
                            FileShare.Read, bufferSize: 4096, FileOptions.SequentialScan);
                        if (source.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length ||
                            !WaveFile.IsWave(header)) continue;
                        source.Position = 0;
                        var audio = AudioCatalog.DescribeLoose(root, file, source, cancellationToken);
                        if (audio.Info is null) continue;
                        source.Position = 0;
                        candidates.Add(new DialogueAudioCandidate(audio, Hash(source, hashBuffer, cancellationToken)));
                    }
                }
            }
        }
        return Resolve(root, full, read.Sha256, table, candidates, cancellationToken);
    }

    /// <summary>Matches exact scene-relative paths; duplicate row keys or candidate identities remain ambiguous.</summary>
    /// <remarks>Only dialogue header columns are projected. Bindings continue to borrow the original source-line
    /// fields and indices without joining the complete table text or building unused conversation rows.</remarks>
    public static DialogueAudioReport Resolve(string sourceRoot, string tablePath, string tableSha256,
        ScriptTable table, IReadOnlyList<DialogueAudioCandidate> candidates,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = Path.GetFullPath(sourceRoot);
        var full = Path.GetFullPath(tablePath);
        var relative = Normalize(Path.GetRelativePath(root, full));
        if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            throw new ArgumentException("The dialogue table must belong to its source root.", nameof(tablePath));

        var supported = SupportsPath(full) && table.Kind == ScriptTableKind.Dialogue &&
                        string.Equals(Path.GetDirectoryName(Path.GetDirectoryName(full)), root,
                            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        var columns = table.Kind == ScriptTableKind.Dialogue ? DialogueTable.ReadColumns(table, cancellationToken) : null;
        var sceneStem = Path.GetFileNameWithoutExtension(full);
        var byPath = candidates.Where(candidate => candidate.Audio.Origin == AudioOrigin.LooseFile)
            .Where(candidate => BelongsToRoot(root, candidate.Audio))
            .GroupBy(candidate => Normalize(candidate.Audio.RelativePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.OrderBy(item => item.Audio.SourcePath, StringComparer.Ordinal).ToArray(),
                StringComparer.OrdinalIgnoreCase);
        var rows = new List<DialogueAudioBinding>();
        foreach (var line in table.Lines.Skip(columns is null ? 0 : 1))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string Field(string name)
            {
                var index = columns is null ? -1 : DialogueTable.IndexOf(columns, name);
                return index >= 0 && index < line.Fields.Count ? line.Fields[index] : "";
            }
            var scene = Field("Scene");
            var conversation = Field("Conver.");
            var thread = Field("Thread");
            var nest = Field("Nest");
            var eligible = supported && string.Equals(scene, sceneStem, StringComparison.OrdinalIgnoreCase) &&
                           IsIdentifier(conversation) && IsIdentifier(thread) && IsIdentifier(nest);
            var expected = eligible ? $"VO/{scene}/{scene}{conversation}{thread}{nest}.sbv" : null;
            var matches = expected is null ? [] : byPath.GetValueOrDefault(expected, []);
            var status = !eligible ? DialogueAudioStatus.Unsupported : matches.Length switch
            {
                0 => DialogueAudioStatus.Missing,
                1 => DialogueAudioStatus.Matched,
                _ => DialogueAudioStatus.Ambiguous
            };
            var reason = status switch
            {
                DialogueAudioStatus.Unsupported => "Requires Dialogue/<scene>.sbt, the same Scene, and single a-z Conver./Thread/Nest fields; other layouts are unverified.",
                DialogueAudioStatus.Missing => "No valid original SBV exists at the exact scene-relative path.",
                DialogueAudioStatus.Ambiguous => "Multiple original files have the same case-insensitive scene-relative identity.",
                _ => "Exact scene-relative identity from the LCP PC corpus layout."
            };
            rows.Add(new DialogueAudioBinding(line.Index, $"{relative}#line={line.Index}", scene, conversation,
                thread, nest, Field("Speaker"), Field("Line"), expected, status, reason, matches));
        }

        var duplicateKeys = rows.Where(row => row.ExpectedPath is not null)
            .GroupBy(row => row.ExpectedPath!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].ExpectedPath is { } expected && duplicateKeys.Contains(expected))
                rows[index] = rows[index] with
                {
                    Status = DialogueAudioStatus.Ambiguous,
                    Reason = "Multiple source rows declare the same scene/conversation/thread/nest identity."
                };
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new DialogueAudioReport(Profile, root, relative, tableSha256, rows);
    }

    /// <summary>Refuses changed content, so an old report cannot play or export a different file.</summary>
    public static byte[] ReadAudio(DialogueAudioCandidate candidate, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (new FileInfo(candidate.Audio.SourcePath).Length != candidate.Audio.Length)
            throw new IOException("The audio file changed after resolution. Refresh the source.");
        var bytes = AudioCatalog.ReadPayload(candidate.Audio);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(Hash(bytes), candidate.Sha256, StringComparison.Ordinal))
            throw new IOException("The audio file changed after resolution. Refresh the source.");
        return bytes;
    }

    /// <summary>Opens the captured loose voice identity for bounded verified preparation or export.</summary>
    /// <param name="candidate">A resolved original voice, including its recorded length and content digest.</param>
    /// <param name="cancellationToken">Cancels before opening the original source.</param>
    /// <returns>A caller-owned cursor; the operation must verify its digest before publishing any output.</returns>
    /// <exception cref="ArgumentException">The candidate is not a complete loose-file voice.</exception>
    /// <exception cref="IOException">The file is unavailable or its captured length changed.</exception>
    internal static FileStream OpenAudioSource(DialogueAudioCandidate candidate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        cancellationToken.ThrowIfCancellationRequested();
        if (candidate.Audio.Origin != AudioOrigin.LooseFile || candidate.Audio.Offset != 0 || candidate.Audio.Length < 0)
            throw new ArgumentException("Dialogue playback requires a resolved original loose voice.", nameof(candidate));
        var source = new FileStream(candidate.Audio.SourcePath, FileMode.Open, FileAccess.Read,
            FileShare.Read, bufferSize: 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            if (source.Length != candidate.Audio.Length)
                throw new IOException("The audio file changed after resolution. Refresh the source.");
            return source;
        }
        catch { source.Dispose(); throw; }
    }

    /// <summary>Accepts only the original directory/extension layout covered by the LCP corpus.</summary>
    internal static bool SupportsPath(string path) =>
        string.Equals(Path.GetExtension(path), ".sbt", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "Dialogue", StringComparison.OrdinalIgnoreCase);

    /// <summary>Leaves numeric, blank and multicharacter naming schemes unsupported.</summary>
    private static bool IsIdentifier(string text) => text.Length == 1 && text[0] is >= 'a' and <= 'z';
    /// <summary>Uses one separator for portable source-relative identity matching.</summary>
    private static string Normalize(string value) => value.Replace('\\', '/');
    /// <summary>Fingerprints the exact original bytes rather than the filename.</summary>
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Fingerprints a voice through the same handle used for metadata, without retaining sample bytes.</summary>
    /// <param name="source">The borrowed complete source positioned at its beginning.</param>
    /// <param name="buffer">One fixed-size scan buffer reused across candidate files.</param>
    /// <param name="cancellationToken">Cancels between bounded reads and before accepting the digest.</param>
    /// <returns>The lowercase digest of the original file, including trailing source metadata.</returns>
    private static string Hash(Stream source, byte[] buffer, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = source.Read(buffer);
            if (count == 0) break;
            hash.AppendData(buffer, 0, count);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Excludes foreign-source references and relative paths that misrepresent their original file.</summary>
    private static bool BelongsToRoot(string root, AudioRef audio)
    {
        var relative = Normalize(Path.GetRelativePath(root, audio.SourcePath));
        return relative != ".." && !relative.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(relative) &&
               string.Equals(relative, Normalize(audio.RelativePath), OperatingSystem.IsWindows()
                   ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>Finds all matching directory spellings without traversing links or choosing a collision winner.</summary>
    private static IEnumerable<string> ChildDirectories(string parent, string name) =>
        Directory.EnumerateDirectories(parent).Where(path =>
            string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase) &&
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0).Order(StringComparer.Ordinal);
}
