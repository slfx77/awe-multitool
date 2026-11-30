// SPDX-License-Identifier: 0BSD
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains the outfit's complete independent source coverage within the existing native-state text budget.</summary>
internal static class BfbbOutfitCoverage
{
    /// <summary>Checks exact encoded sizes before constructing the bounded coverage DOM.</summary>
    /// <param name="coverage">The original independently validated census and classifications.</param>
    /// <param name="cancellationToken">Cancellation before admission and at each retained row.</param>
    /// <returns>Complete object-shaped coverage JSON; no row or reason is truncated.</returns>
    /// <exception cref="NotSupportedException">The complete escaped JSON cannot fit one native-state row.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled admission or publication.</exception>
    /// <remarks>Time is O(R + L) for R rows and L source characters. Additional retained storage is bounded by
    /// the native-state budget. Encoding one candidate string can use at most six times that budget before rejection.</remarks>
    internal static string Serialize(ModelSourceCoverage coverage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        cancellationToken.ThrowIfCancellationRequested();
        Admit(coverage, cancellationToken);
        var elements = new JsonArray();
        foreach (var element in coverage.Elements)
        {
            cancellationToken.ThrowIfCancellationRequested();
            elements.Add(new JsonObject { ["identity"] = element.Identity, ["kind"] = element.Kind });
        }
        var classifications = new JsonArray();
        foreach (var row in coverage.Classifications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            classifications.Add(new JsonObject
            {
                ["identity"] = row.ElementIdentity,
                ["kind"] = row.Kind.ToString(),
                ["reason"] = row.Reason
            });
        }
        var payload = new JsonObject
        {
            ["sourceId"] = coverage.Source.SourceId,
            ["path"] = coverage.Source.Path,
            ["occurrence"] = coverage.Source.OccurrenceId,
            ["censusEvidence"] = coverage.CensusEvidence,
            ["elements"] = elements,
            ["classifications"] = classifications
        }.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.Default });
        cancellationToken.ThrowIfCancellationRequested();
        if (payload.Length > SceneNativeState.MaximumPayloadCharacters) throw TooLarge();
        return payload;
    }

    /// <summary>Counts the exact emitted string tokens and fixed JSON syntax before allocating arrays or objects.</summary>
    private static void Admit(ModelSourceCoverage coverage, CancellationToken cancellationToken)
    {
        long characters = "{\"sourceId\":,\"path\":,\"occurrence\":,\"censusEvidence\":,\"elements\":[],\"classifications\":[]}".Length;
        Charge(ref characters, TokenCharacters(coverage.Source.SourceId));
        Charge(ref characters, TokenCharacters(coverage.Source.Path));
        Charge(ref characters, TokenCharacters(coverage.Source.OccurrenceId));
        Charge(ref characters, TokenCharacters(coverage.CensusEvidence));
        var first = true;
        foreach (var element in coverage.Elements)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Charge(ref characters, "{\"identity\":,\"kind\":}".Length + (first ? 0 : 1));
            Charge(ref characters, TokenCharacters(element.Identity));
            Charge(ref characters, TokenCharacters(element.Kind));
            first = false;
        }
        first = true;
        foreach (var row in coverage.Classifications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Charge(ref characters, "{\"identity\":,\"kind\":,\"reason\":}".Length + (first ? 0 : 1));
            Charge(ref characters, TokenCharacters(row.ElementIdentity));
            Charge(ref characters, TokenCharacters(row.Kind.ToString()));
            Charge(ref characters, TokenCharacters(row.Reason));
            first = false;
        }
    }

    /// <summary>Counts one complete default-escaped token, rejecting a raw string that already exceeds the output budget.</summary>
    private static int TokenCharacters(string? value)
    {
        if (value is null) return 4;
        if (value.Length > SceneNativeState.MaximumPayloadCharacters) throw TooLarge();
        var encoded = JsonEncodedText.Encode(value, JavaScriptEncoder.Default);
        return checked(2 + Encoding.UTF8.GetCharCount(encoded.EncodedUtf8Bytes));
    }

    /// <summary>Stops admission immediately when the complete payload exceeds the existing native-state limit.</summary>
    private static void Charge(ref long characters, int count)
    {
        characters = checked(characters + count);
        if (characters > SceneNativeState.MaximumPayloadCharacters) throw TooLarge();
    }

    /// <summary>Reports that complete source coverage is unsupported without silently dropping rows.</summary>
    private static NotSupportedException TooLarge() =>
        new("BFBB outfit coverage exceeds the native-state JSON text budget; no census rows were discarded.");
}
