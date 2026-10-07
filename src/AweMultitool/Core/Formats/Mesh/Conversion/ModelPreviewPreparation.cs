using System.Security.Cryptography;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Retains prepared model data while deferring the existing GLB writer until a viewer or export requests it.</summary>
/// <remarks>Preparation owns in-memory geometry, animation and encoded texture data; it does not retain source paths for
/// lazy reads. Callers must not mutate the document or returned GLB. Native admission can use the document without
/// invoking the writer. Successful output is reused, while failure or observed cancellation permits a later retry.</remarks>
internal sealed class ModelPreviewPreparation
{
    private readonly object _gate = new();
    private readonly Func<LegacyModelDocument, (byte[]? GlbBytes, int Triangles)> _export;
    private readonly Func<LegacyModelDocument, CancellationToken, (byte[]? GlbBytes, int Triangles)> _exportForFile;
    private byte[]? _glb;
    private byte[]? _fileGlb;
    private int _triangles;
    private int _fileTriangles;
    private bool _exported;
    private bool _fileExported;
    private bool? _requiresSeparateExport;
    private Func<CancellationToken, (byte[]? GlbBytes, int Triangles)>? _sceneBrowserExport;
    private SceneAnimationTimeline? _timeline;

    /// <summary>Captures completed parser output or an already validated GLB without allocating converted output.</summary>
    /// <param name="document">Prepared source-independent model, or null for absent geometry/direct GLB input.</param>
    /// <param name="frames">The existing selected animation's frame count.</param>
    /// <param name="sourceGlb">Validated direct GLB bytes, preserved without rebuilding.</param>
    /// <param name="export">Optional writer seam for focused invocation and failure tests; production uses the existing viewer writer.</param>
    /// <param name="exportForFile">Optional native file writer seam; used only when complete bindings or rest transforms require different output.</param>
    /// <exception cref="ArgumentException">Both a document and direct GLB are supplied.</exception>
    internal ModelPreviewPreparation(LegacyModelDocument? document, int frames, byte[]? sourceGlb = null,
        Func<LegacyModelDocument, (byte[]? GlbBytes, int Triangles)>? export = null,
        Func<LegacyModelDocument, CancellationToken, (byte[]? GlbBytes, int Triangles)>? exportForFile = null)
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
        _exportForFile = exportForFile ?? GltfModelExporter.BuildExportGlbBytes;
    }

    /// <summary>Gets the complete prepared document for native admission and texture export.</summary>
    internal LegacyModelDocument? Document { get; }
    /// <summary>Gets a directly prepared or imported shared scene without constructing an application model.</summary>
    internal ModelDocument? SharedScene { get; private init; }
    /// <summary>Gets the retained simultaneous clip policy for this exact scene, or null for ordinary single-clip presentation.</summary>
    internal SceneAnimationTimeline? AnimationTimeline => _timeline;
    /// <summary>Gets the SHA-256 of the exact retained GLB bytes passed to import; other preparations expose no content fingerprint.</summary>
    internal ReadOnlyMemory<byte> SourceGlbSha256 { get; private init; }
    /// <summary>Gets the explicit import capability requiring the original-byte browser fallback, if any.</summary>
    internal string? NativeUnsupportedReason { get; private init; }
    /// <summary>Gets the selected animation frame count without serializing it.</summary>
    internal int Frames { get; }
    /// <summary>Gets whether preparation produced an application/shared document or direct GLB, before backend-specific geometry admission.</summary>
    internal bool HasContent => Document is not null || SharedScene is not null || _glb is not null;
    /// <summary>Gets the prepared scene count, updated to the browser writer's exact count after successful encoding.</summary>
    internal int Triangles => Volatile.Read(ref _triangles);

    /// <summary>Retains a directly prepared normalized shared scene while deferring GLB generation until it is requested.</summary>
    /// <param name="scene">The immutable source-independent pose input, with prepared materials and relative morph targets.</param>
    /// <param name="frames">The existing selected animation's frame count.</param>
    /// <param name="cancellationToken">Cancels pre-facing pose validation and triangle counting.</param>
    /// <returns>A retained pose input whose native renderer and lazy output requests apply their own capability admission.</returns>
    /// <exception cref="InvalidDataException">The scene still needs source-feature lowering or has invalid presentation domains.</exception>
    /// <exception cref="OperationCanceledException">The source or selection was replaced before preparation completed.</exception>
    /// <remarks>No input stream, texture resolver or donor is retained for future work. Typed facing remains
    /// in the source for native presentation; retaining it does not promise ordinary GLB compatibility.
    /// Direct imported GLBs use FromGlb instead so their exact source bytes remain authoritative.</remarks>
    internal static ModelPreviewPreparation FromScene(ModelDocument scene, int frames, CancellationToken cancellationToken)
        => FromScene(scene, frames, null, cancellationToken);

    /// <summary>Retains a full Shared scene and an optional deferred compatibility encoding for the old browser.</summary>
    /// <param name="scene">Owned native geometry, complete bindings and exact animation.</param>
    /// <param name="frames">The selected animation frame count.</param>
    /// <param name="browserExport">Optional source-independent compatibility producer; file export never uses it.</param>
    /// <param name="cancellationToken">Cancels validation and publication.</param>
    /// <returns>Independent lazy browser and complete file output caches over the same prepared source.</returns>
    /// <remarks>The compatibility producer must retain owned prepared parts only, never reopen paths or borrow a source lease.
    /// Native camera/skin and GPU admission remain separate. Shared GLB encoding still performs its writer-specific
    /// validation and does not silently discard typed presentation that ordinary output cannot represent.</remarks>
    internal static ModelPreviewPreparation FromScene(ModelDocument scene, int frames,
        Func<CancellationToken, (byte[]? GlbBytes, int Triangles)>? browserExport, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        SceneValidation.ValidatePose(scene, cancellationToken);
        SceneValidation.RequirePreparedMaterials(scene, cancellationToken);
        return RetainScene(scene, frames, browserExport, cancellationToken);
    }

    /// <summary>Retains a composed level and its exact simultaneous clip policy for native presentation and deferred output.</summary>
    /// <param name="timeline">The source-independent, bounded selections over the exact prepared scene.</param>
    /// <param name="frames">The existing selected animation's frame count.</param>
    /// <param name="cancellationToken">Cancels validation, triangle counting and publication.</param>
    /// <returns>A preparation retaining the exact policy for playback and deferred export qualification.</returns>
    /// <remarks>Ordinary glTF viewers need not apply simultaneous loops. Native file export uses Shared's
    /// source-bound timeline qualification; ordinary compatibility output keeps the legacy AWE metadata.
    /// Neither route introduces a separate animation clock or changes the retained native playback policy.</remarks>
    internal static ModelPreviewPreparation FromTimeline(SceneAnimationTimeline timeline, int frames,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        var preparation = FromScene(timeline.Document, frames, cancellationToken);
        preparation._timeline = timeline;
        return preparation;
    }

    /// <summary>Retains a structurally valid source scene whose unresolved material requirements still need native and writer admission.</summary>
    /// <param name="scene">The owned source scene, including explicit unresolved material interpretation.</param>
    /// <param name="frames">The selected animation frame count.</param>
    /// <param name="browserExport">The existing owned compatibility producer, invoked only when browser output is requested.</param>
    /// <param name="cancellationToken">Cancels structure validation and publication.</param>
    /// <returns>Retained source content with deferred compatibility output, without claiming native or file-output readiness.</returns>
    /// <remarks>Native and file writers must reject unprepared source materials through their own admission guards.
    /// No input stream, source resolver or mutable caller buffer may be retained by the compatibility producer.</remarks>
    internal static ModelPreviewPreparation FromSourceScene(ModelDocument scene, int frames,
        Func<CancellationToken, (byte[]? GlbBytes, int Triangles)> browserExport, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(browserExport);
        SceneValidation.ValidateStructure(scene, cancellationToken);
        return RetainScene(scene, frames, browserExport, cancellationToken);
    }

    /// <summary>Retains previously validated scene ownership and independent deferred browser/file caches.</summary>
    /// <param name="scene">The owned validated scene.</param><param name="frames">Its selected animation frame count.</param>
    /// <param name="browserExport">Optional owned compatibility callback.</param>
    /// <param name="cancellationToken">Cancels triangle counting and publication.</param>
    /// <returns>The retained preparation without encoding or invoking a compatibility callback.</returns>
    private static ModelPreviewPreparation RetainScene(ModelDocument scene, int frames,
        Func<CancellationToken, (byte[]? GlbBytes, int Triangles)>? browserExport, CancellationToken cancellationToken)
    {
        var triangles = SceneValidation.CountSceneTriangles(scene, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new ModelPreviewPreparation(null, frames)
        {
            SharedScene = scene,
            _sceneBrowserExport = browserExport,
            _triangles = triangles,
            _exported = false
        };
    }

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
            var timeline = AweGlbTimelineReader.Read(scene, cancellationToken);
            var result = new ModelPreviewPreparation(null, 1, bytes)
                { SharedScene = scene, SourceGlbSha256 = fingerprint, _timeline = timeline };
            result._triangles = SceneValidation.CountSceneTriangles(scene, cancellationToken);
            return result;
        }
        catch (NotSupportedException failure)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new ModelPreviewPreparation(null, 1, bytes)
                { NativeUnsupportedReason = failure.Message, SourceGlbSha256 = fingerprint };
        }
    }

    /// <summary>Runs the applicable shared or legacy viewer GLB path only when requested and retains successful output for this selection.</summary>
    /// <param name="cancellationToken">Checked before entry and around the synchronous writer, including cached reads.</param>
    /// <returns>The browser representation and triangle count; null bytes preserve the writer's no-geometry result.</returns>
    /// <exception cref="OperationCanceledException">The caller's token is canceled before output is published.</exception>
    /// <remarks>The shared builder and encoder receive cancellation; legacy callbacks are checked before and after execution.
    /// SharpGLTF's synchronous work between guarded stream writes cannot be interrupted. The caller awaits completion before releasing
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
                var result = EncodeBrowser(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                _glb = result.GlbBytes;
                Volatile.Write(ref _triangles, result.Triangles);
                _exported = true;
            }
            return (_glb, _triangles);
        }
    }

    /// <summary>Chooses the explicit compatibility producer without modifying the full native scene.</summary>
    /// <param name="cancellationToken">Cancellation passed to Shared or the owned compatibility producer.</param>
    /// <returns>The selected browser representation; file output has its own cache when projected.</returns>
    private (byte[]? GlbBytes, int Triangles) EncodeBrowser(CancellationToken cancellationToken)
    {
        if (_sceneBrowserExport is { } browserExport) return browserExport(cancellationToken);
        return SharedScene is { } scene ? EncodeScene(scene, cancellationToken) : _export(Document!);
    }

    /// <summary>Uses Shared's maintained graph builder and encoder for an already normalized presentation.</summary>
    /// <param name="scene">The retained immutable scene; no source or companion is opened.</param>
    /// <param name="cancellationToken">Cancels counting, graph construction and guarded encoding.</param>
    /// <returns>Owned GLB bytes and the exact scene triangle count, or null bytes for an empty presentation.</returns>
    private (byte[]? GlbBytes, int Triangles) EncodeScene(ModelDocument scene, CancellationToken cancellationToken)
    {
        SceneValidation.RequirePreparedMaterials(scene, cancellationToken);
        var triangles = SceneValidation.CountSceneTriangles(scene, cancellationToken);
        if (triangles == 0) return (null, 0);
        var graph = SceneGltfBuilder.Build(scene, GltfExportIntent.Viewer, cancellationToken);
        AweGltfMatrixMetadata.Apply(graph.Model, cancellationToken);
        if (_timeline is not null) AweGltfTimelineMetadata.Apply(graph.Model, _timeline, cancellationToken);
        return (GltfExporter.Encode(graph, cancellationToken), triangles);
    }

    /// <summary>Retains complete generated bindings and native rest matrices while preserving GUI materials and exact original GLB bytes.</summary>
    /// <param name="cancellationToken">Cancellation checked on cached reads and passed through complete-influence encoding.</param>
    /// <returns>The file representation and its own exact triangle count, or no bytes for absent geometry.</returns>
    /// <exception cref="OperationCanceledException">Cancellation occurs before a completed result can be cached.</exception>
    /// <exception cref="NotSupportedException">A remaining compatibility path cannot preserve complete skin influences.</exception>
    /// <remarks>Ordinary models and original GLBs reuse the browser cache. Extended bindings or nonportable rest matrices get at most one
    /// additional successful result for the retained preparation. Both writers serialize through the same gate;
    /// failed or canceled attempts can be retried without replacing either successful cache or the source document.</remarks>
    internal (byte[]? Glb, int Triangles) GetExportGlb(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Document is null)
            {
                if (_sceneBrowserExport is null || SharedScene is not { } scene) return GetGlb(cancellationToken);
                if (!_fileExported)
                {
                    var result = EncodeScene(scene, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    _fileGlb = result.GlbBytes;
                    _fileTriangles = result.Triangles;
                    _fileExported = true;
                }
                return (_fileGlb, _fileTriangles);
            }
            _requiresSeparateExport ??= GltfModelExporter.RequiresSeparateFileExport(Document, cancellationToken);
            if (!_requiresSeparateExport.Value) return GetGlb(cancellationToken);
            if (!_fileExported)
            {
                var result = _exportForFile(Document, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                _fileGlb = result.GlbBytes;
                _fileTriangles = result.Triangles;
                _fileExported = true;
            }
            return (_fileGlb, _fileTriangles);
        }
    }
}
