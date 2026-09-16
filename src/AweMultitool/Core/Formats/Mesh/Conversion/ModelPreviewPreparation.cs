using System.Security.Cryptography;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Retains prepared model data while deferring the existing GLB writer until a viewer or export requests it.</summary>
/// <remarks>Preparation owns in-memory geometry, animation and encoded texture data; it does not retain source paths for
/// lazy reads. Callers must not mutate the document or returned GLB. Native admission can use the document without
/// invoking the writer. Successful output is reused, while failure or observed cancellation permits a later retry.</remarks>
internal sealed class ModelPreviewPreparation
{
    private readonly object _gate = new();
    private readonly Func<ModelDocument, (byte[]? GlbBytes, int Triangles)> _export;
    private byte[]? _glb;
    private int _triangles;
    private bool _exported;

    /// <summary>Captures completed parser output or an already validated GLB without allocating converted output.</summary>
    /// <param name="document">Prepared source-independent model, or null for absent geometry/direct GLB input.</param>
    /// <param name="frames">The existing selected animation's frame count.</param>
    /// <param name="sourceGlb">Validated direct GLB bytes, preserved without rebuilding.</param>
    /// <param name="export">Optional writer seam for focused invocation and failure tests; production uses the existing viewer writer.</param>
    /// <exception cref="ArgumentException">Both a document and direct GLB are supplied.</exception>
    internal ModelPreviewPreparation(ModelDocument? document, int frames, byte[]? sourceGlb = null,
        Func<ModelDocument, (byte[]? GlbBytes, int Triangles)>? export = null)
    {
        if (document is not null && sourceGlb is not null)
        {
            throw new ArgumentException("Prepared models cannot also contain direct GLB input.", nameof(sourceGlb));
        }
        Document = document;
        Frames = frames;
        _triangles = document?.TriangleCount ?? 0;
        _glb = sourceGlb;
        _exported = sourceGlb is not null || document is null;
        _export = export ?? GltfModelExporter.BuildGlbBytes;
    }

    /// <summary>Gets the complete prepared document for native admission and texture export.</summary>
    internal ModelDocument? Document { get; }
    /// <summary>Gets an imported GLB's retained shared scene without constructing an application model or re-exporting.</summary>
    internal SceneDocument? SharedScene { get; private init; }
    /// <summary>Gets the SHA-256 of the exact retained GLB bytes passed to import; other preparations expose no content fingerprint.</summary>
    internal ReadOnlyMemory<byte> SourceGlbSha256 { get; private init; }
    /// <summary>Gets the explicit import capability requiring the original-byte browser fallback, if any.</summary>
    internal string? NativeUnsupportedReason { get; private init; }
    /// <summary>Gets the selected animation frame count without serializing it.</summary>
    internal int Frames { get; }
    /// <summary>Gets whether preparation produced a document or direct GLB, before backend-specific geometry admission.</summary>
    internal bool HasContent => Document is not null || _glb is not null;
    /// <summary>Gets the prepared scene count, updated to the existing writer's exact count after successful export.</summary>
    internal int Triangles => Volatile.Read(ref _triangles);

    /// <summary>Imports a self-contained GLB once while preserving its exact bytes for existing export and explicit fallback.</summary>
    /// <param name="bytes">Validated source bytes retained unchanged by this preparation.</param>
    /// <param name="name">The original display name.</param>
    /// <param name="sourceIdentity">The source identity used by inspection and capture.</param>
    /// <param name="cancellationToken">The selected source and preparation lifetime.</param>
    /// <returns>A native shared scene, or original bytes with an explicit unsupported-capability reason.</returns>
    /// <exception cref="InvalidDataException">The GLB is malformed or exceeds import limits.</exception>
    /// <exception cref="OperationCanceledException">The source or selection was replaced.</exception>
    internal static ModelPreviewPreparation FromGlb(byte[] bytes, string name, string? sourceIdentity,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        cancellationToken.ThrowIfCancellationRequested();
        var fingerprint = SHA256.HashData(bytes);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var scene = SceneGlbImporter.Read(bytes, name, sourceIdentity, cancellationToken: cancellationToken);
            scene = AweGlbMetadataAdapter.Apply(scene, bytes, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var result = new ModelPreviewPreparation(null, 1, bytes) { SharedScene = scene, SourceGlbSha256 = fingerprint };
            result._triangles = scene.Meshes.Sum(mesh => mesh.Primitives.Sum(primitive => primitive.Indices.Count / 3));
            return result;
        }
        catch (NotSupportedException failure)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new ModelPreviewPreparation(null, 1, bytes)
                { NativeUnsupportedReason = failure.Message, SourceGlbSha256 = fingerprint };
        }
    }

    /// <summary>Runs the existing viewer GLB writer only when requested and retains successful output for this selection.</summary>
    /// <param name="cancellationToken">Checked before entry and around the synchronous writer, including cached reads.</param>
    /// <returns>The original viewer/export bytes and triangle count; null bytes preserve the writer's no-geometry result.</returns>
    /// <exception cref="OperationCanceledException">The caller's token is canceled before output is published.</exception>
    /// <remarks>The synchronous writer is not interrupted internally. Its caller awaits completion before releasing
    /// preparation work. Concurrent requests serialize through one gate; a waiting request checks cancellation when
    /// admitted. Failed/canceled attempts are not cached and do not discard the native document.</remarks>
    internal (byte[]? Glb, int Triangles) GetGlb(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_exported)
            {
                var result = _export(Document!);
                cancellationToken.ThrowIfCancellationRequested();
                _glb = result.GlbBytes;
                Volatile.Write(ref _triangles, result.Triangles);
                _exported = true;
            }
            return (_glb, _triangles);
        }
    }
}
