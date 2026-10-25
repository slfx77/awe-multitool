using System.Globalization;
using System.Text.Json;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.CommandLine;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>
///     Hosts the three.js model viewer in a WebView2 and drives it from C#.
/// </summary>
/// <remarks>
///     <para>
///         The page is served through a virtual host rather than <c>file://</c>: it is an ES module with an
///         import map, which an opaque origin blocks, and the virtual origin is also what makes
///         <c>window.chrome.webview</c> available.
///     </para>
///     <para>
///         GLB bytes are handed over by writing them into the virtual-host folder and having the page
///         <c>fetch()</c> them. Passing multi-megabyte levels as base64 inside a script string would inflate
///         them by a third and push the whole payload through the scripting channel.
///     </para>
/// </remarks>
public sealed partial class ModelViewerControl : UserControl, IDisposable
{
    private const string VirtualHost = "model-viewer-assets";
    private const string PayloadHost = "model-viewer-payload";
    private static readonly string[] DisplayStringKeys =
        ["Viewer.Title", "Viewer.Loading", "Viewer.Failed", "Viewer.ContextLost", "Viewer.Converting", "Viewer.HintLevel", "Viewer.HintModel", "Viewer.NoDrawableGeometry"];
    private readonly ModelViewerPayloadNames _payloadNames = new();
    private IWindowWorkflowServices? _windowServices;
    private IWindowWorkflowServices? _loadStatus;
    private DisplayLanguage? _displayLanguage;
    private string? _emptyViewReason;
    private string? _emptyViewSourceName;

    /// <summary>
    ///     Brings the viewer back after the browser or GPU process dies, reloading the model that was on
    ///     screen. Bounded, so a model that reliably kills the renderer cannot loop forever.
    /// </summary>
    private const int MaxRecoveryAttempts = 2;

    private readonly string _assetsDirectory =
        Path.Combine(AppContext.BaseDirectory, "Assets");

    private string _controlMode = "orbit";
    private bool _disposed;
    private bool _hostMapped;
    private string _idlePromptKey = "Viewer.IdleLevel";
    private Task? _initializationTask;
    private double _lastEyeHeight;

    // Kept so the viewer can restore itself after a renderer crash without the host re-converting.
    private byte[]? _lastGlb;
    private bool _lastWasLevel;
    private long _loadGeneration;
    private bool _messageHooked;

    private TaskCompletionSource<bool>? _pageReady;
    private bool _processHooked;
    private int _recoveryAttempts;
    private bool _webViewInitialized;
    private bool _presentationActive = true;
    private bool _hasAnimation;

    /// <summary>Retains pane activity and stops hidden animation without resetting the current pose or camera.</summary>
    /// <param name="active">Whether the containing workflow is visible and selected.</param>
    /// <returns>The existing page bridge operation; the containing pane retains and drains this task.</returns>
    /// <remarks>Reactivation never restores play intent. A fresh page receives the retained activity before any model load.</remarks>
    internal Task SetPresentationActiveAsync(bool active)
    {
        _presentationActive = active;
        if (_disposed) return Task.CompletedTask;
        if (!active) AnimateButton.IsChecked = false;
        AnimateButton.IsEnabled = active && _hasAnimation;
        return ExecuteScriptSafeAsync($"setPresentationActive({Lower(active)})");
    }

    /// <summary>Constructs the retained controls; window services are assigned separately.</summary>
    public ModelViewerControl()
    {
        InitializeComponent();
        UpdateModeUi(_controlMode);
        Unloaded += OnUnloaded;
    }

    /// <summary>Assigns the owning window's display and status services without initializing or replacing the viewer.</summary>
    /// <param name="services">Borrowed services retained until this control is disposed.</param>
    /// <exception cref="ArgumentNullException">The services are null.</exception>
    /// <exception cref="ObjectDisposedException">The viewer is already disposed.</exception>
    /// <exception cref="InvalidOperationException">A different window owner was already assigned.</exception>
    /// <remarks>Detached camera menu items receive explicit localization ownership before the menu is first opened.</remarks>
    internal void BindWindowServices(IWindowWorkflowServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReferenceEquals(_windowServices, services)) return;
        if (_windowServices is not null)
            throw new InvalidOperationException("The viewer is already bound to another window owner.");

        var localization = services.Localization;
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, localization);
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(CameraViewsFlyout, localization);
        foreach (var item in CameraViewsFlyout.Items)
            Slfx77.Multitool.WinUI.Localization.Localization.SetContext(item, localization);
        RefreshEmptyPlaceholder();
        _windowServices = services;
        _displayLanguage = localization.Language;
        _displayLanguage.Changed += OnDisplayLanguageChanged;
        _ = RefreshDisplayStringsAsync();
    }

    /// <summary>
    ///     The input path a copied camera pose should name, set by whichever tab loaded the model.
    ///     Pressing P in the viewer copies ready-to-run <c>capture</c> arguments built around it.
    /// </summary>
    public string? CaptureSource { get; set; }

    /// <summary>
    ///     Source-selection switches that must accompany <see cref="CaptureSource" />, such as an
    ///     explicit Granny clip. The viewer adds the current absolute animation time itself.
    /// </summary>
    public string? CaptureOptions { get; set; }

    /// <summary>What the page reported about the last loaded scene, for troubleshooting.</summary>
    public string? Diagnostics { get; private set; }

    /// <summary>Raised once the page reports a model has finished loading.</summary>
    public event EventHandler? ModelLoaded;

    public async Task InitializeAsync()
    {
        if (_webViewInitialized || _disposed)
        {
            return;
        }

        var initialization = _initializationTask ??= InitializeCoreAsync();
        await initialization;

        // A failed attempt clears the cached task so a later selection can retry.
        if (!_webViewInitialized && ReferenceEquals(_initializationTask, initialization))
        {
            _initializationTask = null;
        }
    }

    /// <summary>Loads a GLB. <paramref name="isLevel" /> starts the camera in fly mode.</summary>
    /// <param name="glbBytes">Captured GLB bytes retained for recovery until explicitly cleared.</param>
    /// <param name="isLevel">Whether to use level navigation defaults.</param>
    /// <param name="preserveCamera">Whether the existing camera is retained.</param>
    /// <param name="walkEyeHeight">
    ///     Eye height in world units for walk mode. Deriving it from the scene bounds puts the camera
    ///     several storeys up in a level this size, so levels pass a real body height instead.
    /// </param>
    /// <remarks>Allocates load identity before initialization can yield. Explicit clearing or a newer request
    /// invalidates this load before staging or script publication, including initialization retries.</remarks>
    /// <param name="status">The caller's captured preview authority, retained with this payload through renderer recovery.</param>
    public async Task LoadGlbAsync(
        byte[] glbBytes, bool isLevel = false, bool preserveCamera = false, double walkEyeHeight = 0,
        IWindowWorkflowServices? status = null)
    {
        ArgumentNullException.ThrowIfNull(glbBytes);
        var generation = Interlocked.Increment(ref _loadGeneration);
        _emptyViewReason = null;
        _emptyViewSourceName = null;
        RefreshEmptyPlaceholder();
        _loadStatus = status;
        _lastGlb = glbBytes;
        _lastWasLevel = isLevel;
        _lastEyeHeight = walkEyeHeight;

        // A crashed renderer leaves the control initialised-but-dead, so try to come back up first.
        if (!_webViewInitialized)
        {
            await InitializeAsync();
            if (!_webViewInitialized)
            {
                return;
            }
        }

        if (_disposed || generation != Volatile.Read(ref _loadGeneration)) return;

        // Each load gets its own file. Reusing one name races the page, which may still hold the
        // previous payload open — the write then fails with a sharing violation and every later
        // selection fails the same way, leaving the viewport stuck on a stale model.
        var payloadName = _payloadNames.FileName(generation);
        var payloadPath = Path.Combine(_assetsDirectory, payloadName);
        var created = false;
        try
        {
            await using var payload = new FileStream(payloadPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.Read, 64 * 1024, FileOptions.Asynchronous);
            created = true;
            await payload.WriteAsync(glbBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (created) DeleteOwnedPayload(payloadPath);
            if (!_disposed && generation == Volatile.Read(ref _loadGeneration))
                SetErrorResource("Viewer.StageFailed", ex.Message);
            return;
        }

        if (_disposed || generation != Volatile.Read(ref _loadGeneration))
        {
            DeleteOwnedPayload(payloadPath);
            return;
        }

        var eyeHeight = walkEyeHeight > 0 && double.IsFinite(walkEyeHeight)
            ? walkEyeHeight.ToString(CultureInfo.InvariantCulture)
            : "0";

        await ExecuteScriptSafeAsync(
            $"setPresentationActive({Lower(_presentationActive)}); " +
            $"loadModel({JsonSerializer.Serialize($"https://{VirtualHost}/{payloadName}")}, " +
            $"{Lower(isLevel)}, {Lower(preserveCamera)}, {eyeHeight})");

        PrunePayloads(generation);
    }

    /// <summary>Deletes only this viewer's superseded payloads, ignoring files still held by the page.</summary>
    /// <param name="keepGeneration">The current load identity, or long.MaxValue during final disposal.</param>
    private void PrunePayloads(long keepGeneration)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_assetsDirectory, _payloadNames.SearchPattern))
            {
                if (_payloadNames.TryGetGeneration(Path.GetFileName(file), out var generation) &&
                    (generation < keepGeneration || keepGeneration == long.MaxValue))
                {
                    DeleteOwnedPayload(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Housekeeping only.
        }
    }

    /// <summary>Deletes one owned regular payload file; foreign names, directories and reparse points are preserved.</summary>
    /// <param name="path">A path constructed or enumerated directly under the existing asset directory.</param>
    private void DeleteOwnedPayload(string path)
    {
        if (!_payloadNames.TryGetGeneration(Path.GetFileName(path), out _) ||
            !string.Equals(Path.GetFullPath(Path.GetDirectoryName(path)!), Path.GetFullPath(_assetsDirectory),
                StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0)
                File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another request may still be serving the file; this owner's later cleanup can retry.
        }
    }

    /// <summary>
    ///     Empties the viewport, optionally explaining why rather than falling back to the idle prompt.
    /// </summary>
    /// <remarks>
    ///     A model with nothing to draw — a <c>BLOCKING_*</c> collision volume, say — is not the same as
    ///     no selection, and showing "select something" over a deliberate selection reads as a failure
    ///     of the tool rather than a fact about the asset.
    ///     Explicit clearing also retires the cached recovery payload so a later browser-process failure cannot reload it.
    /// </remarks>
    /// <param name="reason">Optional empty-view explanation.</param>
    /// <param name="noGeometrySourceName">Source display name retained for a localized no-geometry explanation; null keeps a raw reason unchanged.</param>
    /// <returns>The clear command, after synchronously retiring recovery payload and its status authority.</returns>
    public Task ClearAsync(string? reason = null, string? noGeometrySourceName = null)
    {
        _emptyViewReason = reason;
        _emptyViewSourceName = noGeometrySourceName;
        RefreshEmptyPlaceholder();
        _lastGlb = null;
        _loadStatus = null;
        _hasAnimation = false;
        AnimateButton.IsEnabled = false;
        Interlocked.Increment(ref _loadGeneration);
        return ExecuteScriptSafeAsync(
            $"clearModel({JsonSerializer.Serialize(reason ?? string.Empty)}, {JsonSerializer.Serialize(noGeometrySourceName)})");
    }

    /// <summary>Sets an application-owned viewer status whose resource can refresh in place.</summary>
    public Task SetViewerStatusAsync(string resourceKey) =>
        ExecuteScriptSafeAsync($"setStatusKey({JsonSerializer.Serialize(resourceKey)})");

    /// <summary>Shows caller data and removes any previous localized summary binding.</summary>
    public void SetInfo(string text) => UiText.SetValue(InfoText, TextBlock.TextProperty, text);

    /// <summary>Retains one localized model summary without reloading the displayed model.</summary>
    public void SetInfoResource(string key, params object?[] arguments) =>
        UiText.Bind(InfoText, TextBlock.TextProperty, key, arguments);

    /// <summary>The prompt shown before anything is selected. Levels and models word it differently.</summary>
    /// <param name="resourceKey">The nonblank resource key retained until window binding and page initialization.</param>
    /// <exception cref="ArgumentNullException">The resource key is null.</exception>
    /// <exception cref="ArgumentException">The resource key is empty or whitespace.</exception>
    /// <remarks>
    ///     Remembered as well as sent: tabs set this in their constructor, long before the page exists,
    ///     and a fresh page after a renderer crash starts from the HTML literal again.
    /// </remarks>
    public void SetIdlePromptKey(string resourceKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceKey);
        _idlePromptKey = resourceKey;
        if (_disposed) return;
        RefreshEmptyPlaceholder();
        _ = RefreshDisplayStringsAsync();
    }

    /// <summary>Shows the retained empty selection even before a compatibility browser is needed.</summary>
    private void RefreshEmptyPlaceholder()
    {
        if (_emptyViewSourceName is { } sourceName)
            UiText.Bind(PlaceholderText, TextBlock.TextProperty, "Viewer.NoDrawableGeometry", sourceName);
        else if (!string.IsNullOrEmpty(_emptyViewReason))
            UiText.SetValue(PlaceholderText, TextBlock.TextProperty, _emptyViewReason);
        else
            UiText.Bind(PlaceholderText, TextBlock.TextProperty, _idlePromptKey);
    }

    /// <summary>Sends display text only; the page keeps its model, camera, animation clock and selection.</summary>
    private void OnDisplayLanguageChanged(object? sender, EventArgs args) => _ = RefreshDisplayStringsAsync();

    /// <summary>Updates an initialized page from one catalog snapshot owned by this viewer's injected window.</summary>
    /// <returns>Completion of the display-only script, or completed work while unbound, uninitialized or disposed.</returns>
    private Task RefreshDisplayStringsAsync()
    {
        if (_disposed || !_webViewInitialized || _displayLanguage is not { } language) return Task.CompletedTask;
        var catalog = language.Catalog;
        var pairs = DisplayStringKeys.Select(key => JsonSerializer.Serialize(key) + ":" + JsonSerializer.Serialize(catalog.GetString(key)));
        var payload = "{" + string.Join(",", pairs) + ",\"idle\":" + JsonSerializer.Serialize(catalog.GetString(_idlePromptKey)) + "}";
        return ExecuteScriptSafeAsync($"setDisplayStrings({payload})");
    }

    public void SetError(string? message)
    {
        UiText.SetValue(ErrorText, TextBlock.TextProperty, message ?? string.Empty);
        ErrorText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Retains an application error caption through display-language changes without reloading the model.</summary>
    /// <param name="key">The application-owned display resource.</param>
    /// <param name="arguments">Original source names or diagnostic details, retained without translation.</param>
    public void SetErrorResource(string key, params object?[] arguments)
    {
        UiText.Bind(ErrorText, TextBlock.TextProperty, key, arguments);
        ErrorText.Visibility = Visibility.Visible;
    }

    public void SetLoading(bool loading)
    {
        LoadingRing.IsActive = loading;
        LoadingRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Detaches events, retires status authority and closes the owned browser resources.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Unloaded -= OnUnloaded;
        if (_displayLanguage is { } language) language.Changed -= OnDisplayLanguageChanged;
        _displayLanguage = null;
        _emptyViewReason = null;
        _emptyViewSourceName = null;
        _windowServices = null;
        _loadStatus = null;

        // The original this is modelled on never tears the WebView down, which leaks the browser
        // process and keeps the message handler alive past the control.
        try
        {
            if (ModelWebView.CoreWebView2 is { } core)
            {
                if (_messageHooked)
                {
                    core.WebMessageReceived -= OnWebMessageReceived;
                    _messageHooked = false;
                }

                if (_processHooked)
                {
                    core.ProcessFailed -= OnProcessFailed;
                    _processHooked = false;
                }
            }

            // Closing the control is what ends the browser processes; skipping it orphans them.
            ModelWebView.Close();
        }
        catch (InvalidOperationException)
        {
            // Already torn down by the framework.
        }

        _lastGlb = null;
        PrunePayloads(long.MaxValue);
    }

    private static string Lower(bool value) => value ? "true" : "false";

    private void OnUnloaded(object sender, RoutedEventArgs e) => Dispose();

    /// <summary>Initializes the existing local page, restoring retained pane activity before any model recovery or load.</summary>
    /// <returns>The page-ready attempt, with initialization errors reported through the existing viewer boundary.</returns>
    private async Task InitializeCoreAsync()
    {
        try
        {
            await ModelWebView.EnsureCoreWebView2Async();

            var settings = ModelWebView.CoreWebView2.Settings;
            settings.AreDefaultContextMenusEnabled = false;
#if DEBUG
            settings.AreDevToolsEnabled = true;
#else
            settings.AreDevToolsEnabled = false;
#endif
            // Fly and walk use Ctrl as a slow modifier, so Ctrl+W and Ctrl+F must not reach the host.
            settings.AreBrowserAcceleratorKeysEnabled = false;

            Directory.CreateDirectory(_assetsDirectory);

            // Registering the same virtual host twice throws, and re-initialisation after a renderer
            // crash reaches this a second time with CoreWebView2 still alive.
            if (!_hostMapped)
            {
                ModelWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    VirtualHost, _assetsDirectory, CoreWebView2HostResourceAccessKind.Allow);
                // The shared page permits this origin for headless capture payloads. Intercept it
                // in the GUI as well so an absolute URI in a crafted GLB cannot escape to DNS or
                // the network when there is no headless payload mapping.
                ModelWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    PayloadHost, _assetsDirectory, CoreWebView2HostResourceAccessKind.DenyCors);
                _hostMapped = true;
            }

            if (!_messageHooked)
            {
                ModelWebView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
                _messageHooked = true;
            }

            if (!_processHooked)
            {
                // Without this the control cannot tell that its renderer died: the viewport simply
                // stays blank and every later selection appears to do nothing.
                ModelWebView.CoreWebView2.ProcessFailed += OnProcessFailed;
                _processHooked = true;
            }

            _pageReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            ModelWebView.CoreWebView2.Navigate($"https://{VirtualHost}/mesh-viewer.html");
            await _pageReady.Task.WaitAsync(TimeSpan.FromSeconds(15));

            _webViewInitialized = true;
            await SetPresentationActiveAsync(_presentationActive);
            // The fresh page starts before any payload is loaded. Restore stopped intent after a restart,
            // including when the pane has already become active again since its previous departure.
            if (AnimateButton.IsChecked != true) await ExecuteScriptSafeAsync("setAnimating(false)");
            await RefreshDisplayStringsAsync();
            // Clearing may precede the first page or a renderer restart. Replay only its caption;
            // a newer load already retired this empty state and owns its own status.
            if (_lastGlb is null)
                await ExecuteScriptSafeAsync(
                    $"clearModel({JsonSerializer.Serialize(_emptyViewReason ?? string.Empty)}, {JsonSerializer.Serialize(_emptyViewSourceName)})");
            PlaceholderText.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            // Deliberately broad: this runs under an async void caller, where an escaping exception
            // terminates the application instead of surfacing anywhere useful.
            Console.WriteLine($"[AweMultitool] viewer init failed: {ex}");
            SetErrorResource("Viewer.StartFailed", ex.Message);
        }
    }

    /// <summary>Retries the retained browser payload with the same admitted status authority after a renderer failure.</summary>
    /// <param name="sender">The failed browser controller.</param><param name="args">The native process failure.</param>
    private async void OnProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args)
    {
        Console.WriteLine($"[AweMultitool] WebView2 process failed: {args.ProcessFailedKind}");

        // Browser-process failure tears down CoreWebView2 entirely; a renderer or GPU failure only
        // needs the page reloading.
        _webViewInitialized = false;
        _initializationTask = null;
        _pageReady = null;

        if (_disposed || _recoveryAttempts >= MaxRecoveryAttempts)
        {
            SetLoading(false);
            SetErrorResource("Viewer.StoppedResponding");
            return;
        }

        _recoveryAttempts++;
        SetErrorResource("Viewer.RestartedAfterFailure", args.ProcessFailedKind);
        var generation = Volatile.Read(ref _loadGeneration);
        var glb = _lastGlb;
        var status = _loadStatus;
        var wasLevel = _lastWasLevel;
        var eyeHeight = _lastEyeHeight;

        try
        {
            await InitializeAsync();
            if (!_disposed && _webViewInitialized && glb is not null &&
                generation == Volatile.Read(ref _loadGeneration))
            {
                await LoadGlbAsync(glb, wasLevel, preserveCamera: false, eyeHeight, status);
                SetError(null);
                _recoveryAttempts = 0;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AweMultitool] viewer recovery failed: {ex}");
            SetErrorResource("Viewer.RestartFailed", ex.Message);
        }
    }

    private async Task ExecuteScriptSafeAsync(string script)
    {
        if (!_webViewInitialized || _disposed)
        {
            return;
        }

        try
        {
            await ModelWebView.ExecuteScriptAsync(script);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // The WebView is shutting down; nothing useful to report.
        }
    }

    /// <summary>Receives existing page events while preventing inactive loads from enabling animation or stealing focus.</summary>
    /// <param name="sender">The existing local WebView page.</param>
    /// <param name="args">Its serialized ready, load, recovery, diagnostics or camera event.</param>
    /// <remarks>Context restoration retains the admitted payload status authority. Legacy page messages carry no document identity.</remarks>
    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            using var document = JsonDocument.Parse(args.TryGetWebMessageAsString());
            var root = document.RootElement;
            switch (root.GetProperty("type").GetString())
            {
                case "ready":
                    _pageReady?.TrySetResult(true);
                    break;

                case "loaded":
                    SetError(null);
                    if (root.TryGetProperty("diagnostics", out var diagnostics))
                    {
                        Diagnostics = diagnostics.ToString();
                        Console.WriteLine($"[AweMultitool] viewer diagnostics: {Diagnostics}");
                    }

                    // Only models that carry an animation can be played, so the toggle follows the
                    // clip count the page reports rather than being permanently available.
                    _hasAnimation = root.TryGetProperty("clips", out var clips) && clips.GetInt32() > 0;
                    AnimateButton.IsEnabled = _presentationActive && _hasAnimation;

                    // Keyboard navigation only reaches the page while the WebView holds focus.
                    if (_presentationActive) ModelWebView.Focus(FocusState.Programmatic);
                    ModelLoaded?.Invoke(this, EventArgs.Empty);
                    break;

                case "error":
                    // The page reports its own load failures; without this the control would keep
                    // showing a stale success message over a broken scene.
                    SetLoading(false);
                    if (root.TryGetProperty("message", out var message))
                        SetError(message.GetString());
                    else
                        SetErrorResource("Viewer.LoadFailed");
                    break;

                case "contextlost":
                    SetErrorResource("Viewer.RestoringGraphicsContext");
                    break;

                case "contextrestored":
                    // The context comes back empty, so put the model back on screen.
                    SetError(null);
                    if (_lastGlb is { } restored)
                    {
                        _ = LoadGlbAsync(restored, _lastWasLevel, preserveCamera: false, _lastEyeHeight, _loadStatus);
                    }

                    break;

                case "controlMode":
                    if (root.TryGetProperty("mode", out var mode) && mode.GetString() is { } modeName)
                    {
                        _controlMode = modeName;
                        UpdateModeUi(modeName);
                    }

                    break;

                case "pose":
                    CopyPoseToClipboard(root);
                    break;

                default:
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Malformed message from the page; ignore.
        }
    }

    /// <summary>
    ///     Formats the camera pose the page reported as ready-to-run <c>capture</c> arguments and puts
    ///     them on the clipboard — the bridge from "I can see it here" to a headless reproduction.
    /// </summary>
    /// <remarks>
    ///     FOV and the viewport size are not part of the camera's position, but omitting them replays
    ///     the same look direction at a different zoom and aspect, which reads as a different angle.
    /// </remarks>
    /// <param name="pose">The legacy page pose message; it carries no load identity, so stale pose provenance remains unverified.</param>
    private void CopyPoseToClipboard(JsonElement pose)
    {
        // An unavailable or retired source has no replayable command, including native-only appearances.
        var source = CaptureSource;
        if (string.IsNullOrWhiteSpace(source)) return;
        var status = _loadStatus;
        var inv = CultureInfo.InvariantCulture;
        double Value(string name) => pose.TryGetProperty(name, out var p) ? p.GetDouble() : 0;

        var sourceOptions = string.IsNullOrWhiteSpace(CaptureOptions)
            ? string.Empty
            : " " + CaptureOptions.Trim();
        var text = string.Format(
            inv,
            "capture {0}{1} --animation-time {2:R} " +
            "--camera-x {3:R} --camera-y {4:R} --camera-z {5:R} " +
            "--yaw {6:R} --pitch {7:R} --fov {8:R} --width {9:0} --height {10:0} " +
            "-o capture.png",
            PowerShellCommandText.QuoteLiteral(source), sourceOptions, Value("animationTime"),
            Value("x"), Value("y"), Value("z"),
            Value("yaw"), Value("pitch"), Value("fov"),
            Value("width"), Value("height"));

        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        status?.SetStatusResource("Status.ModelViewerControlxaml.1", text);
    }

    private void UpdateModeUi(string mode)
    {
        OrbitModeButton.IsChecked = mode == "orbit";
        FlyModeButton.IsChecked = mode == "fly";
        WalkModeButton.IsChecked = mode == "walk";
    }

    private async void Mode_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement { Tag: string mode })
            {
                _controlMode = mode;
                UpdateModeUi(mode);
                await ExecuteScriptSafeAsync($"setControlMode({JsonSerializer.Serialize(mode)})");
            }
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
    }

    private async void ViewPreset_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement { Tag: string preset })
            {
                await ExecuteScriptSafeAsync($"setViewPreset({JsonSerializer.Serialize(preset)})");
            }
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
    }

    private async void Wireframe_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await ExecuteScriptSafeAsync($"setWireframe({Lower(WireframeButton.IsChecked == true)})");
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
    }

    /// <summary>Applies explicit Animate semantics only while the containing pane is active.</summary>
    /// <param name="sender">The retained animation toggle.</param>
    /// <param name="e">The user click; stale inactive clicks only reinforce stopped presentation.</param>
    private async void Animate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_presentationActive)
            {
                await SetPresentationActiveAsync(false);
                return;
            }
            await ExecuteScriptSafeAsync($"setAnimating({Lower(AnimateButton.IsChecked == true)})");
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
    }
}
