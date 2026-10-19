// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Globalization;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Retains a bounded set of exact original 3DMa names and owned same-stem material payloads.</summary>
/// <remarks>Only 0MF2 containers and revision-one material types zero through two have an admitted context.
/// Missing names remain absent; unsupported named materials remain explicit failures when selected.
/// No texture, polygon raster state or unrelated chunk body is interpreted here.</remarks>
internal sealed class GrnOmtMaterialCatalog
{
    /// <summary>The maximum material occurrences admitted by one model's catalog.</summary>
    internal const int MaximumEntries = 4096;
    /// <summary>Aggregate admitted raw payload, possible copied trailer and name bytes.</summary>
    internal const int MaximumRetainedBytes = 16 * 1024 * 1024;
    private readonly Dictionary<string, GrnOmtMaterialBinding> _bindings = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unsupported = new(StringComparer.Ordinal);

    /// <summary>Creates an empty catalog whose source is always borrowed for bounded eager preparation.</summary>
    private GrnOmtMaterialCatalog() { }

    /// <summary>Captures original named material occurrences while leaving the caller's cursor and ownership intact.</summary>
    /// <param name="source">Readable, seekable container at its original payload origin, borrowed until return.</param>
    /// <param name="identity">The exact loose path or existing asset occurrence identity.</param>
    /// <param name="reference">The existing asset reference for archived input, or null for a loose path.</param>
    /// <param name="containerSha256">An already measured complete digest, or null; unrelated bodies are not read for hashing.</param>
    /// <param name="cancellationToken">Cancels directory parsing, bounded payload reads and admission.</param>
    /// <returns>An owned catalog retaining no cursor or resolver callback.</returns>
    /// <exception cref="InvalidDataException">Names are ambiguous, material extents are malformed, or retention limits fail.</exception>
    /// <exception cref="NotSupportedException">The container revision is outside the verified 0MF2 context.</exception>
    internal static GrnOmtMaterialCatalog Read(Stream source, string identity, AssetReference? reference,
        string? containerSha256, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(identity);
        if (!source.CanRead || !source.CanSeek)
        {
            throw new ArgumentException("The OMT material source must be readable and seekable.", nameof(source));
        }
        var origin = source.Position;
        using var input = new BorrowedReadOnlyRangeStream(source, origin, source.Length - origin, cancellationToken);
        if (input.Length < 8)
        {
            throw new InvalidDataException("The OMT material container cannot hold its complete header.");
        }
        Span<byte> header = stackalloc byte[8];
        input.ReadExactly(header);
        if (OmtFile.GetVersion(header) != 2)
        {
            throw new NotSupportedException("Granny OMT material binding supports the verified 0MF2 container only.");
        }
        input.Position = 0;
        var directory = OmtFile.ReadOriginalNames(input, cancellationToken);
        var result = new GrnOmtMaterialCatalog();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        long retainedBytes = 0;
        foreach (var entry in directory.SourceEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Type != OmtFile.MaterialType)
            {
                continue;
            }
            if (++count > MaximumEntries)
            {
                throw new NotSupportedException("Granny OMT material catalogs exceed their 4,096-entry limit.");
            }
            if (!names.Add(entry.Name))
            {
                throw new InvalidDataException($"OMT material registration '{entry.Name}' is ambiguous across original occurrences.");
            }
            if (entry.Length > OmMaterialFile.MaximumSourcePayloadBytes)
            {
                throw new InvalidDataException($"OMT material '{entry.Name}' exceeds its 1 MiB payload limit.");
            }
            // Source-preserving parsing may copy the complete trailer. Charge its worst case before allocation.
            retainedBytes += 2L * entry.Length + 2L * entry.Name.Length;
            if (retainedBytes > MaximumRetainedBytes)
            {
                throw new NotSupportedException("Granny OMT material catalogs exceed their 16 MiB retained-byte limit.");
            }
            using var range = new BorrowedReadOnlyRangeStream(input, entry.Offset, entry.Length, cancellationToken);
            var bytes = SourceFileRead.ReadRemainingBytes(range, identity, entry.Length,
                cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (bytes.Length < 4)
            {
                throw new InvalidDataException($"OMT material '{entry.Name}' cannot hold its revision and type.");
            }
            if (BinaryPrimitives.ReadInt16BigEndian(bytes) != 1 ||
                BinaryPrimitives.ReadInt16BigEndian(bytes.AsSpan(2)) is < 0 or > 2)
            {
                result._unsupported.Add(entry.Name);
                continue;
            }
            var material = OmMaterialFile.ParseSource(bytes, entry.Name, cancellationToken);
            var element = string.Create(CultureInfo.InvariantCulture, $"3DMa:{entry.Id}:directory:{entry.Ordinal}");
            var location = new SceneSourceLocation(identity, element, entry.Offset, entry.Length, reference);
            result._bindings.Add(entry.Name, new GrnOmtMaterialBinding(material, location, bytes,
                entry.Id, entry.Ordinal, containerSha256));
            cancellationToken.ThrowIfCancellationRequested();
        }
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Resolves the exact original registration name without basename, case, canvas or largest-image guesses.</summary>
    /// <param name="registrationName">The original Granny texture's __ObjectName registration, unchanged.</param>
    /// <param name="cancellationToken">Cancels before looking up any retained material.</param>
    /// <returns>The exact owned occurrence, or null when the named material is absent.</returns>
    /// <exception cref="NotSupportedException">That exact name exists but its material layout is unsupported.</exception>
    internal GrnOmtMaterialBinding? Resolve(string registrationName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(registrationName);
        if (_unsupported.Contains(registrationName))
        {
            throw new NotSupportedException(
                $"OMT material '{registrationName}' has an unsupported revision or type; only revision one types zero through two are admitted.");
        }
        return _bindings.GetValueOrDefault(registrationName);
    }
}
