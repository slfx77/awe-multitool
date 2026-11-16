// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Sources;

namespace AweMultitool.CLI;

/// <summary>Serial portrait publication with stable filenames and durable per-item results.</summary>
internal static class ActorThumbnailBatch
{
    /// <summary>Creates a flat safe filename while distinguishing equal names in different source directories.</summary>
    internal static string OutputName(string identity, string? sourceId = null)
    {
        var normalized = identity.Replace('\\', '/');
        var stem = Path.GetFileNameWithoutExtension(normalized);
        var safe = new string(stem.Take(48).Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes((sourceId ?? "") + "\n" + normalized)));
        return (safe.Length == 0 ? "actor" : safe) + "-" + hash[..24] + ".png";
    }

    /// <summary>Renders selected candidates one at a time; existing files and unsupported actors remain explicit.</summary>
    /// <param name="identities">Original relative model identities from the retained catalog.</param>
    /// <param name="output">The requested output directory.</param>
    /// <param name="size">Square image extent in pixels.</param>
    /// <param name="filter">Optional case-insensitive substring of the original identity.</param>
    /// <param name="limit">Maximum selected candidates attempted, including skipped and unsupported inputs.</param>
    /// <param name="force">Permits replacement only after a complete image is prepared; valid cached artwork remains reusable.</param>
    /// <param name="render">Prepares and publishes one PNG, returning true only when its pixels came from persistent cache.</param>
    /// <param name="progress">Receives concise per-item and report paths.</param>
    /// <param name="token">Cancels before further work while retaining completed images and report rows.</param>
    /// <param name="sourceId">Exact installation identity, also separating outputs from different installations.</param>
    /// <returns>Zero for completed selections, one for partial failures, two for no supported result, or 130 for cancellation.</returns>
    internal static async Task<int> RunAsync(IEnumerable<string> identities, string output, int size, string? filter,
        int limit, bool force, Func<string, string, int, bool, CancellationToken, Task<bool>> render,
        TextWriter progress, CancellationToken token, string? sourceId = null)
    {
        if (size is < 1 or > 2048) throw new ArgumentOutOfRangeException(nameof(size));
        if (limit < 1) throw new ArgumentOutOfRangeException(nameof(limit));
        token.ThrowIfCancellationRequested();
        var selected = identities.Where(id => string.IsNullOrEmpty(filter) || id.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(limit).ToArray();
        Directory.CreateDirectory(output);
        var report = Path.Combine(output, $"actor-thumbnails-{DateTime.UtcNow:yyyyMMddTHHmmssfff}-{Guid.NewGuid():N}.jsonl");
        await using var reportStream = new FileStream(report, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        await using var writer = new StreamWriter(reportStream, new UTF8Encoding(false));
        await writer.WriteLineAsync(new JsonObject
        {
            ["type"] = "batch",
            ["sourceId"] = sourceId,
            ["size"] = size,
            ["selected"] = selected.Length,
            ["filter"] = filter,
            ["force"] = force
        }.ToJsonString());
        await writer.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        await progress.WriteLineAsync("Report: " + Path.GetFullPath(report));
        var generated = 0;
        var cached = 0;
        var skipped = 0;
        var failed = 0;
        var unsupported = 0;
        var canceled = false;
        foreach (var identity in selected)
        {
            var path = Path.Combine(output, OutputName(identity, sourceId));
            var status = "generated";
            string? reason = null;
            try
            {
                token.ThrowIfCancellationRequested();
                if (!force && File.Exists(path)) { skipped++; status = "skipped-existing"; }
                else
                {
                    if (await render(identity, path, size, force, token).ConfigureAwait(false))
                    {
                        cached++;
                        status = "cached";
                    }
                    else
                    {
                        generated++;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            { status = "canceled"; canceled = true; }
            catch (ModelSourceRetirementException) { throw; }
            catch (NotSupportedException error) { unsupported++; status = "unsupported"; reason = error.Message; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            { failed++; status = "failed"; reason = error.Message; }
            await writer.WriteLineAsync(new JsonObject
            {
                ["source"] = identity,
                ["status"] = status,
                ["output"] = Path.GetFullPath(path),
                ["size"] = size,
                ["reason"] = reason
            }.ToJsonString());
            await writer.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            await progress.WriteLineAsync($"{status}: {identity}" + (reason is null ? "" : " — " + reason));
            if (canceled) break;
        }
        var code = canceled ? 130 : failed > 0 ? 1 : generated + cached + skipped == 0 ? 2 : unsupported > 0 ? 1 : 0;
        await writer.WriteLineAsync(new JsonObject
        {
            ["type"] = "summary",
            ["selected"] = selected.Length,
            ["generated"] = generated,
            ["cached"] = cached,
            ["skippedExisting"] = skipped,
            ["unsupported"] = unsupported,
            ["failed"] = failed,
            ["canceled"] = canceled,
            ["exitCode"] = code
        }.ToJsonString());
        await progress.WriteLineAsync($"Generated {generated}; cached {cached}; existing {skipped}; unsupported {unsupported}; failed {failed}.");
        return code;
    }
}
