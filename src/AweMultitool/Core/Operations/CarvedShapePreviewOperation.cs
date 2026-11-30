using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Omt;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares explicitly untextured recovered geometry for the existing native scene presenter.</summary>
/// <remarks>The exact scan range uses the existing strict revision-two parser and OMT polygon preparation.
/// No companion, material visibility, directory occurrence or original render state is inferred. Preparation
/// borrows the scan handle, writes nothing and retains only owned geometry. Work is linear in parsed corners;
/// source bytes and expanded geometry retain the existing OMT source and appearance limits.</remarks>
internal sealed class CarvedShapePreviewOperation : IExecutableOperation<CarvedShapePreviewRequest, ModelDocument>
{
    /// <summary>The existing strict OMT source-byte ceiling, checked before opening a range cursor.</summary>
    internal const long MaximumShapeBytes = OmShapeFile.MaximumSourceBytes;
    private const long MaximumGeometryBytes = 512L * 1024 * 1024;

    /// <summary>Parses and prepares independent geometry away from the native UI thread.</summary>
    /// <param name="request">The original range and provenance, borrowed through completion.</param>
    /// <param name="cancellationToken">Cancels bounded reads, polygon expansion, validation and result transfer.</param>
    /// <returns>One ordinary static Shared scene without textures, inferred companions or retained source readers.</returns>
    public Task<ModelDocument> ExecuteAsync(CarvedShapePreviewRequest request,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Prepare(request, cancellationToken), cancellationToken);

    /// <summary>Validates the entire original extent before converting every admitted polygon for inspection.</summary>
    /// <param name="request">The borrowed scan occurrence; source identity is metadata only.</param>
    /// <param name="token">Cancellation observed before every read and geometry-publication boundary.</param>
    /// <returns>Owned geometry with explicit range provenance and an untextured-preview diagnostic.</returns>
    private static ModelDocument Prepare(CarvedShapePreviewRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Asset);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SourceIdentity);
        token.ThrowIfCancellationRequested();
        var asset = request.Asset;
        if (asset.Kind != CarvedKind.Shape)
            throw new ArgumentException("Shape preview requires a recovered shape.", nameof(request));
        if (asset.Length > MaximumShapeBytes)
            throw new LocalizedPreviewException("Recovery.Preview.ShapeLimit");
        using var input = new ReadOnlyFileRangeStream(request.Source, asset.Offset, asset.Length);
        var shape = OmShapeFile.ParseSource(input, asset.SuggestedName, token);
        AdmitGeometry(shape, token);
        var vertices = new List<SceneVertex>();
        var indices = new List<int>();
        var normalFallbacks = new List<int>();
        var materialIds = new JsonArray();
        foreach (var polygon in shape.Polygons)
        {
            token.ThrowIfCancellationRequested();
            OmtPolygonPreparation.Append(polygon, shape, vertices, indices, normalFallbacks, token);
            materialIds.Add(JsonValue.Create(polygon.MaterialChunkId));
        }
        if (indices.Count == 0) throw new InvalidDataException("The recovered shape has no previewable triangles.");
        var primitive = new ScenePrimitive(shape.Name, vertices, indices, materialIndex: 0,
            colorEncoding: SceneColorEncoding.UnsignedByteNormalized,
            extrasJson: OmtPolygonPreparation.Metadata(normalFallbacks));
        var identity = string.Create(CultureInfo.InvariantCulture,
            $"{request.SourceIdentity}\0recovered-shape:{asset.Offset}:{asset.Length}");
        var metadata = new JsonObject
        {
            ["aweRecoveredShape"] = new JsonObject
            {
                ["sourceIdentity"] = request.SourceIdentity,
                ["offset"] = asset.Offset,
                ["length"] = asset.Length,
                ["origin"] = asset.Origin.ToString(),
                ["version"] = shape.Version,
                ["materialPolicy"] = "unresolved-companions",
                ["materialChunkIds"] = materialIds
            }
        }.ToJsonString();
        var document = new ModelDocument("OMT recovery", shape.Name, [new SceneDefinition(shape.Name, [0])],
            [new SceneNode(shape.Name, Matrix4x4.Identity, meshIndex: 0, extrasJson: metadata)],
            [new SceneMesh(shape.Name, [primitive])],
            [new SceneMaterial("Recovered geometry", Vector4.One, doubleSided: true, unlit: false)],
            sourceIdentity: identity, extrasJson: metadata, units: SceneUnits.Unknown,
            sourceBasis: new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ, SceneHandedness.RightHanded,
                normalizedByReader: true, provenance: SceneValueProvenance.ReverseEngineered,
                evidence: "OMT preview negates source Z, retains polygon fan order and maps V to 1+V; physical units remain unknown."),
            diagnostics: [new SceneDiagnostic("awt.omt.recovered-geometry",
                DocumentText.Resource("Recovery.Preview.ShapeDiagnostic"))]);
        SceneValidation.Validate(document, token);
        token.ThrowIfCancellationRequested();
        return document;
    }

    /// <summary>Applies the existing OMT appearance estimate before allocating expanded polygon buffers.</summary>
    /// <param name="shape">The fully parsed, strictly bounded original shape.</param>
    /// <param name="token">Cancellation between source polygons.</param>
    private static void AdmitGeometry(OmShape shape, CancellationToken token)
    {
        var bytes = checked(4096 + 48L * shape.Vertices.Length + 48L * shape.Normals.Length);
        foreach (var polygon in shape.Polygons)
        {
            token.ThrowIfCancellationRequested();
            bytes = checked(bytes + 512 + 256L * polygon.Vertices.Length);
            if (bytes > MaximumGeometryBytes) throw new LocalizedPreviewException("Recovery.Preview.ShapeLimit");
        }
        if (bytes > MaximumGeometryBytes) throw new LocalizedPreviewException("Recovery.Preview.ShapeLimit");
    }
}
