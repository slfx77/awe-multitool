using AweMultitool.Core.Install;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Composes stateless shared processing for both application entry points.</summary>
internal static class AweOperations
{
    private const string OriginalAssetExportId = "asset.export-original";
    private const string OriginalAssetBatchExportId = "asset.export-original.batch";
    private const string ModelExportId = "model.export-glb";
    private const string ModelTextureExportId = "model.export-texture";
    private const string GrannyModelPreparationId = "model.granny.prepare-conversion";
    private const string GrannyAnimationPreparationId = "model.granny.prepare-animation";
    private const string DialogueAudioId = "dialogue.prepare-audio";
    private const string AudioPreviewId = "audio.prepare-preview";
    private const string ArchivePreviewId = "archive.prepare-preview";
    private const string ArchiveModelPreviewId = "archive.prepare-model-preview";
    private const string ArchiveModelThumbnailId = "archive.prepare-model-thumbnail";
    private const string ArchiveExtractionId = "archive.extract";
    private const string CarvedAssetExportId = "archive.export-recovered";
    private const string CarvedCanvasPreviewId = "archive.prepare-recovered-canvas";
    private const string CarvedWavePreviewId = "archive.prepare-recovered-wave";
    private const string CarvedShapePreviewId = "archive.prepare-recovered-shape";
    private const string CarveScanId = "archive.scan-recovered";
    private const string AudioExportId = "audio.export-wav";
    private const string TextureExportId = "image.export-png";
    private const string SceneExportId = "scene.export-png";
    private const string GridExportId = "map.gen4.export-png";
    private const string SceneGridExportId = "map.scene.export-png";
    private const string EntityRecordExportId = "entity.export-records";
    private const string SceneRecordExportId = "scene.export-records";
    private const string ScriptExportId = "script.export";
    private const string ScriptTableTsvId = "script.export-tsv";
    private const string GameSetupId = "game.setup";
    private const string LevelExportId = "level.export-glb";
    private static readonly string[] AssetInputs = ["asset"];
    private static readonly string[] ModelInputs = ["ase", "omt", "grn", "gr2", "glb"];
    private static readonly string[] GrannyInputs = ["grn", "gr2"];
    private static readonly string[] GrannyAnimationInputs = ["gr2"];
    private static readonly string[] DialogueInputs = ["sbv"];
    private static readonly string[] AudioInputs = ["wav", "omt"];
    private static readonly string[] ArchiveInputs = ["hdr", "cab", "omt", "iso", "bin", "img", "cue"];
    private static readonly string[] ArchivePreviewInputs = ["cabinet-entry", "omt-entry"];
    private static readonly string[] ArchiveModelPreviewInputs = ["omt-shape-entry", "omt", "ase", "grn", "gr2"];
    private static readonly string[] ArchiveModelThumbnailInputs = ["omt-shape-entry", "omt", "ase", "grn", "gr2", "glb"];
    private static readonly string[] CarvedInputs = ["omt"];
    private static readonly string[] TextureInputs = ["image", "canvas"];
    private static readonly string[] SceneInputs = ["scene"];
    private static readonly string[] GridInputs = ["gen4-walk-grid"];
    private static readonly string[] EntityRecordInputs = ["gen4-level", "def", "gen4-script"];
    private static readonly string[] SceneRecordInputs = ["scene", "chapter"];
    private static readonly string[] ScriptInputs = ["gam", "script-table"];
    private static readonly string[] ScriptTableInputs = ["script-table"];
    private static readonly string[] GameSetupInputs = ["jimmy-neutron-install"];
    private static readonly string[] LevelInputs = ["omt"];
    private static readonly string[] PortablePlatforms = ["windows", "linux", "macos"];
    private static readonly CapabilityRegistry Registry = CreateRegistry();

    /// <summary>Writes the existing executable registry through Shared's invariant, portable report format.</summary>
    /// <param name="output">A borrowed writable stream, left open on success, cancellation or failure.</param>
    /// <param name="cancellationToken">Cancels between report entries and during writes.</param>
    /// <returns>Completion after the JSON report is flushed; cancellation or output failure may leave partial output.</returns>
    /// <remarks>This reports registered processing contracts, not complete format-revision or renderer parity.</remarks>
    internal static Task WriteCapabilitiesAsync(Stream output, CancellationToken cancellationToken = default) =>
        CapabilityReportWriter.WriteAsync(Registry, output, cancellationToken);

    /// <summary>Prevalidates an explicit Granny 2 animation before a conversion job starts emitting outputs.</summary>
    /// <param name="animationPath">The exact selected source, retained by the caller through preparation.</param>
    /// <param name="cancellationToken">The independent job cancellation token.</param>
    /// <returns>A validated parsed tree owned by the caller and reusable by serialized model requests.</returns>
    internal static Task<Gr2TypeTree> PrepareGrannyAnimationAsync(string animationPath,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<string, Gr2TypeTree>(GrannyAnimationPreparationId, animationPath, cancellationToken);

    /// <summary>Prepares one Granny conversion through the same readers and builders used by interactive loading.</summary>
    /// <param name="request">Captured source selection, borrowed resolver and optional ordered texture observer.</param>
    /// <param name="cancellationToken">The independent job cancellation token.</param>
    /// <returns>An owned model or null for animation-only input; failures retain earlier committed outputs.</returns>
    internal static Task<LegacyModelDocument?> PrepareGrannyModelAsync(GrannyModelPreparationRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<GrannyModelPreparationRequest, LegacyModelDocument?>(
            GrannyModelPreparationId, request, cancellationToken);

    /// <summary>Publishes a captured merged-table plan through the portable TSV operation.</summary>
    /// <param name="request">The ordered borrowed tables and exact independent output destination.</param>
    /// <param name="cancellationToken">The export job's token, independent of preview selection cancellation.</param>
    /// <returns>True after completed publication; original serialization, I/O and cancellation failures propagate.</returns>
    internal static Task<bool> ExportScriptTsvAsync(ScriptTableTsvRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<ScriptTableTsvRequest, bool>(ScriptTableTsvId, request, cancellationToken);

    /// <summary>Publishes authored walk grids and tile maps through the shared GUI and CLI operation.</summary>
    /// <param name="request">The retained scene or source-bound opener and exact destination family.</param>
    /// <param name="cancellationToken">The export lifetime, independent of preview selection.</param>
    /// <returns>Ordered completed publications; failures leave earlier completed outputs intact.</returns>
    internal static Task<SceneGridExportResult> ExportSceneGridsAsync(SceneGridExportRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<SceneGridExportRequest, SceneGridExportResult>(
            SceneGridExportId, request, cancellationToken);

    /// <summary>Runs the independent game setup or restore operation used by native controls and the fix command.</summary>
    /// <param name="request">The captured game folder, options and optional ordered outcome observer.</param>
    /// <param name="cancellationToken">Stops between complete file actions without linking Explore cancellation.</param>
    /// <returns>Complete or partial outcomes, preserving the first expected failure or cancellation.</returns>
    internal static Task<GameSetupResult> SetupGameAsync(
        GameSetupRequest request, CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<GameSetupRequest, GameSetupResult>(GameSetupId, request, cancellationToken);

    /// <summary>Assembles a captured level or exact prop through the same interchange path for GUI and CLI.</summary>
    /// <param name="request">The original source, options, retained reader when supplied, and output plan.</param>
    /// <param name="cancellationToken">The export lifetime, propagated through assembly and atomic publication.</param>
    /// <returns>Lightweight source diagnostics and the actual committed GLB result.</returns>
    internal static Task<LevelExportResult> ExportLevelAsync(
        LevelExportRequest request, CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<LevelExportRequest, LevelExportResult>(LevelExportId, request, cancellationToken);

    /// <summary>Publishes one recovered occurrence through the registered portable range/PNG adapter.</summary>
    /// <param name="request">The original container handle and output plan retained until the operation completes.</param>
    /// <param name="cancellationToken">The independent export cancellation token.</param>
    /// <returns>True after successful publication; item failures propagate to the caller's existing reporting policy.</returns>
    internal static Task<bool> ExportCarvedAsync(CarvedAssetExportRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<CarvedAssetExportRequest, bool>(CarvedAssetExportId, request, cancellationToken);

    /// <summary>Prepares a recovered canvas from its retained scan handle without copying or reopening its source.</summary>
    /// <param name="request">The exact borrowed range, kept readable until preparation drains.</param>
    /// <param name="cancellationToken">Cancels bounded metadata inspection, decoding and result transfer.</param>
    /// <returns>Independent RGBA pixels suitable for the existing shared image presentation.</returns>
    internal static Task<Slfx77.Multitool.Core.Media.DecodedImage> PrepareCarvedCanvasAsync(
        CarvedCanvasPreviewRequest request, CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<CarvedCanvasPreviewRequest, Slfx77.Multitool.Core.Media.DecodedImage>(
            CarvedCanvasPreviewId, request, cancellationToken);

    /// <summary>Prepares a recovered WAVE from its retained scan range for independently owned native playback.</summary>
    /// <param name="request">The original handle and occurrence, borrowed through complete preparation.</param>
    /// <param name="cancellationToken">Cancels streaming copy, metadata inspection and ownership transfer.</param>
    /// <returns>The owned immutable input; playback and waveform readers must retire before its final release.</returns>
    internal static Task<AudioPreviewSelection> PrepareCarvedWaveAsync(CarvedWavePreviewRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<CarvedWavePreviewRequest, AudioPreviewSelection>(
            CarvedWavePreviewId, request, cancellationToken);

    /// <summary>Prepares an exact recovered shape as explicitly untextured native-preview geometry.</summary>
    /// <param name="request">The original scan handle, range and identity, retained until preparation drains.</param>
    /// <param name="cancellationToken">Cancels strict parsing, geometry conversion and validation.</param>
    /// <returns>An independent static scene; no original material companions or render state are inferred.</returns>
    internal static Task<Slfx77.Multitool.Core.Models.ModelDocument> PrepareCarvedShapeAsync(
        CarvedShapePreviewRequest request, CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<CarvedShapePreviewRequest, Slfx77.Multitool.Core.Models.ModelDocument>(
            CarvedShapePreviewId, request, cancellationToken);

    /// <summary>Scans an independent recovery input and transfers its exact source owners to the caller.</summary>
    /// <param name="request">The original file or folder and existing recovery filter policy.</param>
    /// <param name="cancellationToken">Cancels scanning before source ownership transfers.</param>
    /// <returns>The retained source results and per-container failures; dispose after every admitted export retires.</returns>
    internal static Task<CarveScanResult> ScanCarvedAsync(CarveScanRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<CarveScanRequest, CarveScanResult>(CarveScanId, request, cancellationToken);

    /// <summary>Executes legacy ordered archive extraction through registered format adapters and shared publication.</summary>
    /// <param name="request">The captured source, overwrite destination and synchronous presentation observers.</param>
    /// <param name="cancellationToken">The independent operation token.</param>
    /// <returns>The committed file count; failures propagate while previously completed files remain.</returns>
    internal static Task<int> ExtractArchiveAsync(ArchiveExtractionRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<ArchiveExtractionRequest, int>(ArchiveExtractionId, request, cancellationToken);

    /// <summary>Probes a prepared archive record through the portable preview adapter.</summary>
    /// <param name="request">The immutable file and image limit; the caller retains the file and source lease through preview retirement.</param>
    /// <param name="cancellationToken">Selection and source cancellation.</param>
    /// <returns>An owned decoded image or WAVE admission with an optional factory that borrows the prepared file.</returns>
    internal static Task<ArchivePreviewResult> PrepareArchivePreviewAsync(
        ArchivePreviewRequest request, CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<ArchivePreviewRequest, ArchivePreviewResult>(
            ArchivePreviewId, request, cancellationToken);

    /// <summary>Prepares an exact model occurrence with its catalog-local material, image and explicit animation companions.</summary>
    /// <param name="request">The borrowed catalog, exact occurrence and reader options retained by the caller's source lease.</param>
    /// <param name="cancellationToken">Source replacement and selected-preview cancellation.</param>
    /// <returns>Owned normalized appearance using the existing Models preparation and native admission path.</returns>
    internal static Task<ModelPreviewPreparation> PrepareArchiveModelPreviewAsync(
        ArchiveModelPreviewRequest request, CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<ArchiveModelPreviewRequest, ModelPreviewPreparation>(
            ArchiveModelPreviewId, request, cancellationToken);

    /// <summary>Prepares native Files model artwork and a same-read fingerprint through the portable operation registry.</summary>
    /// <param name="request">Original occurrence and companion catalog, retained under the caller's source lease.</param>
    /// <param name="cancellationToken">Source replacement and artwork cancellation.</param>
    /// <returns>Owned model preparation and bounded exact-read identity; rendering remains a separate native operation.</returns>
    internal static Task<ModelThumbnailPreparation> PrepareArchiveModelThumbnailAsync(
        ArchiveModelPreviewRequest request, CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<ArchiveModelPreviewRequest, ModelThumbnailPreparation>(
            ArchiveModelThumbnailId, request, cancellationToken);

    /// <summary>Prepares one captured sound through the registered bounded portable operation.</summary>
    /// <param name="reference">The exact source range retained by the caller's browser lease.</param>
    /// <param name="cancellationToken">Selection and source cancellation.</param>
    /// <returns>An immutable prepared-file selection whose ownership transfers to the caller.</returns>
    internal static Task<AudioPreviewSelection> PrepareAudioPreviewAsync(
        AweMultitool.Core.Formats.Audio.AudioRef reference, CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<AweMultitool.Core.Formats.Audio.AudioRef, AudioPreviewSelection>(
            AudioPreviewId, reference, cancellationToken);

    /// <summary>Prepares or exports one verified voice through the same registered portable implementation.</summary>
    /// <param name="request">The captured voice identity and optional independent export destination.</param>
    /// <param name="cancellationToken">The caller's preparation or job cancellation.</param>
    /// <returns>A result whose temporary preview ownership transfers to the native session, or a permanent export.</returns>
    internal static Task<DialogueAudioResult> PrepareDialogueAudioAsync(DialogueAudioRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<DialogueAudioRequest, DialogueAudioResult>(DialogueAudioId, request, cancellationToken);

    /// <summary>Executes original-byte export without retaining application sources or linking preview cancellation.</summary>
    /// <param name="request">The planned output and borrowed source; the caller retains its source owner until completion.</param>
    /// <param name="cancellationToken">The independent export job cancellation token.</param>
    /// <returns>The shared operation's committed destination, byte length and original-payload hash.</returns>
    internal static Task<OriginalAssetExportResult> ExportOriginalAsync(OriginalAssetExportRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<OriginalAssetExportRequest, OriginalAssetExportResult>(
            OriginalAssetExportId, request, cancellationToken);

    /// <summary>Executes the same model GLB operation for CLI documents and retained GUI preparations.</summary>
    /// <param name="request">The captured input, encoding intent and destination retained by the caller through completion.</param>
    /// <param name="cancellationToken">The independent job token, without implicit browser or selection cancellation.</param>
    /// <returns>The committed GLB path and writer triangle count, including the existing no-geometry result.</returns>
    internal static Task<ModelExportResult> ExportModelAsync(ModelExportRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<ModelExportRequest, ModelExportResult>(ModelExportId, request, cancellationToken);

    /// <summary>Executes prepared model-texture output for both GUI and CLI callers.</summary>
    /// <param name="request">The retained texture occurrence and source-relative destination.</param>
    /// <param name="cancellationToken">Independent operation cancellation.</param>
    /// <returns>The shared writer's committed PNG path.</returns>
    internal static Task<string> ExportModelTextureAsync(ModelTextureExportRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<ModelTextureExportRequest, string>(ModelTextureExportId, request, cancellationToken);

    /// <summary>Executes an immutable archive selection through the shared ordered runner and the common item-failure adapter.</summary>
    /// <param name="request">The copied plan and synchronous observers; its caller retains every borrowed source owner until termination.</param>
    /// <param name="cancellationToken">The independent job token, including cancellation at shared observer boundaries.</param>
    /// <returns>Ordered original-record outcomes; expected failures do not discard successful files or stop later items.</returns>
    /// <exception cref="OperationCanceledException">The batch was canceled; no partial list is returned, but earlier observations and committed files remain.</exception>
    /// <remarks>Observers execute on the runner's thread and must not directly update native controls. Cancellation after a file commits can suppress its completion observation; cancellation never rolls back that file.</remarks>
    internal static Task<IReadOnlyList<SequentialOperationItemResult<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>>> ExportOriginalBatchAsync(
        SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>> request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>,
            IReadOnlyList<SequentialOperationItemResult<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>>>(
            OriginalAssetBatchExportId, request, cancellationToken);

    /// <summary>Registers portable preview, conversion and export handlers before either entry point uses them.</summary>
    /// <returns>A private registry that remains unchanged while export jobs run.</returns>
    private static CapabilityRegistry CreateRegistry()
    {
        var registry = new CapabilityRegistry();
        registry.Register<GrannyModelPreparationRequest, LegacyModelDocument?>(
            new OperationCapability(GrannyModelPreparationId, "Operation.PrepareGrannyModel", GrannyInputs, PortablePlatforms, []),
            new GrannyModelPreparationOperation());
        registry.Register<string, Gr2TypeTree>(
            new OperationCapability(GrannyAnimationPreparationId, "Operation.PrepareGrannyAnimation", GrannyAnimationInputs, PortablePlatforms, []),
            new GrannyAnimationPreparationOperation());
        registry.Register<LevelExportRequest, LevelExportResult>(
            new OperationCapability(LevelExportId, "Operation.Export", LevelInputs, PortablePlatforms, []),
            new LevelExportOperation());
        registry.Register<GameSetupRequest, GameSetupResult>(
            new OperationCapability(GameSetupId, "GameSetup.Title", GameSetupInputs, PortablePlatforms, []),
            new GameSetupOperation());
        registry.Register<AudioExportRequest, bool>(
            new OperationCapability(AudioExportId, "Operation.Export", AudioInputs, PortablePlatforms, []),
            new AudioExportOperation());
        registry.Register<TextureExportRequest, bool>(
            new OperationCapability(TextureExportId, "Operation.Export", TextureInputs, PortablePlatforms, []),
            new TextureExportOperation());
        registry.Register<SceneExportRequest, bool>(
            new OperationCapability(SceneExportId, "Operation.Export", SceneInputs, PortablePlatforms, []),
            new SceneExportOperation());
        registry.Register<Gen4GridExportRequest, bool>(
            new OperationCapability(GridExportId, "Operation.Export", GridInputs, PortablePlatforms, []),
            new Gen4GridExportOperation());
        registry.Register<SceneGridExportRequest, SceneGridExportResult>(
            new OperationCapability(SceneGridExportId, "Operation.Export", SceneInputs, PortablePlatforms, []),
            new SceneGridExportOperation());
        registry.Register<EntityRecordExportRequest, bool>(
            new OperationCapability(EntityRecordExportId, "Operation.Export", EntityRecordInputs, PortablePlatforms, []),
            new EntityRecordExportOperation());
        registry.Register<SceneRecordExportRequest, bool>(
            new OperationCapability(SceneRecordExportId, "Operation.Export", SceneRecordInputs, PortablePlatforms, []),
            new SceneRecordExportOperation());
        registry.Register<ScriptExportRequest, bool>(
            new OperationCapability(ScriptExportId, "Operation.Export", ScriptInputs, PortablePlatforms, []),
            new ScriptExportOperation());
        registry.Register<ScriptTableTsvRequest, bool>(
            new OperationCapability(ScriptTableTsvId, "Operation.Export", ScriptTableInputs, PortablePlatforms, []),
            new ScriptTableTsvOperation());
        registry.Register<ArchivePreviewRequest, ArchivePreviewResult>(
            new OperationCapability(ArchivePreviewId, "Archive.Loading", ArchivePreviewInputs, PortablePlatforms, []),
            new ArchivePreviewOperation());
        registry.Register<ArchiveModelPreviewRequest, ModelPreviewPreparation>(
            new OperationCapability(ArchiveModelPreviewId, "Archive.Loading", ArchiveModelPreviewInputs, PortablePlatforms, []),
            new ArchiveModelPreviewOperation());
        registry.Register<ArchiveModelPreviewRequest, ModelThumbnailPreparation>(
            new OperationCapability(ArchiveModelThumbnailId, "Archive.Loading", ArchiveModelThumbnailInputs, PortablePlatforms, []),
            new ArchiveModelThumbnailOperation());
        registry.Register<CarvedAssetExportRequest, bool>(
            new OperationCapability(CarvedAssetExportId, "Archive.Export", CarvedInputs, PortablePlatforms, []),
            new CarvedAssetExportOperation());
        registry.Register<CarvedCanvasPreviewRequest, Slfx77.Multitool.Core.Media.DecodedImage>(
            new OperationCapability(CarvedCanvasPreviewId, "Archive.Loading", CarvedInputs, PortablePlatforms, []),
            new CarvedCanvasPreviewOperation());
        registry.Register<CarvedWavePreviewRequest, AudioPreviewSelection>(
            new OperationCapability(CarvedWavePreviewId, "Archive.Loading", CarvedInputs, PortablePlatforms, []),
            new CarvedWavePreviewOperation());
        registry.Register<CarvedShapePreviewRequest, Slfx77.Multitool.Core.Models.ModelDocument>(
            new OperationCapability(CarvedShapePreviewId, "Archive.Loading", CarvedInputs, PortablePlatforms, []),
            new CarvedShapePreviewOperation());
        registry.Register<CarveScanRequest, CarveScanResult>(
            new OperationCapability(CarveScanId, "Archive.Loading", CarvedInputs, PortablePlatforms, []),
            new CarveScanOperation());
        registry.Register<ArchiveExtractionRequest, int>(
            new OperationCapability(ArchiveExtractionId, "Archive.Export", ArchiveInputs, PortablePlatforms, []),
            new ArchiveExtractionOperation());
        registry.Register<AweMultitool.Core.Formats.Audio.AudioRef, AudioPreviewSelection>(
            new OperationCapability(AudioPreviewId, "Audio.Idle", AudioInputs, PortablePlatforms, []),
            new AudioPreviewOperation());
        registry.Register<DialogueAudioRequest, DialogueAudioResult>(
            new OperationCapability(DialogueAudioId, "Dialogue.AudioResolving", DialogueInputs, PortablePlatforms, []),
            new DialogueAudioOperation());
        registry.Register<ModelTextureExportRequest, string>(
            new OperationCapability(ModelTextureExportId, "Operation.Export", ModelInputs, PortablePlatforms, []),
            new ModelTextureExportOperation());
        registry.Register<ModelExportRequest, ModelExportResult>(
            new OperationCapability(ModelExportId, "Operation.Export", ModelInputs, PortablePlatforms, []),
            new ModelExportOperation());
        registry.Register<OriginalAssetExportRequest, OriginalAssetExportResult>(
            new OperationCapability(OriginalAssetExportId, "Archive.Export", AssetInputs, PortablePlatforms, []),
            new OriginalAssetExportOperation());
        registry.Register<SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>,
            IReadOnlyList<SequentialOperationItemResult<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>>>(
            new OperationCapability(OriginalAssetBatchExportId, "Archive.Export", AssetInputs, PortablePlatforms, []),
            new SequentialOperation<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(ArchiveExportItemOperation.CreateRecoverable()));
        return registry;
    }
}
