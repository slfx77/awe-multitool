// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>Browses the existing folder scan without guessing clips or changing source-default animation policy.</summary>
public sealed partial class ModelsTab
{
    private long _animationBrowserRevision;
    private bool _animationBrowserOpen;

    /// <summary>Revokes transient suggestions without canceling catalog loading or an admitted explicit choice.</summary>
    private void ResetAnimationBrowser()
    {
        _animationBrowserOpen = false;
        ++_animationBrowserRevision;
        AnimationBrowserFlyout.Hide();
        AnimationSourceSearch.ItemsSource = null;
        AnimationSourceSearch.Text = string.Empty;
        AnimationSourceSearch.IsSuggestionListOpen = false;
        AnimationBrowserHint.Visibility = Visibility.Collapsed;
    }

    /// <summary>Opens same-generation candidates from the already-inspected folder; no file is selected automatically.</summary>
    /// <param name="sender">The source-browser button.</param><param name="args">The explicit native activation.</param>
    private async void AnimationBrowser_Opening(object sender, object args)
    {
        if (_disposed || Workflow.IsClosing || _catalogAdmissionRequest is not null ||
            _animationCatalog is null || SelectedRow is not ModelEntry { Source: ModelSource.Granny1 or ModelSource.Granny2 })
        {
            return;
        }
        _animationBrowserOpen = true;
        ++_animationBrowserRevision;
        AnimationSourceSearch.Text = string.Empty;
        await RefreshAnimationSuggestionsAsync();
    }

    /// <summary>Prevents a late metadata result from reopening a dismissed browser.</summary>
    /// <param name="sender">The owned flyout.</param><param name="args">The native close notification.</param>
    private void AnimationBrowser_Closed(object sender, object args)
    {
        _animationBrowserOpen = false;
        ++_animationBrowserRevision;
    }

    /// <summary>Searches only captured metadata; entered text never grants file-opening authority.</summary>
    /// <param name="sender">The owned source search.</param><param name="args">Distinguishes typing from suggestion captions.</param>
    private async void AnimationSourceSearch_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput && _animationBrowserOpen)
        {
            await RefreshAnimationSuggestionsAsync();
        }
    }

    /// <summary>Uses the existing scan worker and fifty-result Archive browser policy, rejecting obsolete source/row/query results.</summary>
    /// <returns>Completion after bounded metadata search and current-result publication, or canceled replacement.</returns>
    private async Task RefreshAnimationSuggestionsAsync()
    {
        if (!_animationBrowserOpen || _animationCatalog is not { } catalog ||
            SelectedRow is not ModelEntry { Source: ModelSource.Granny1 or ModelSource.Granny2 } entry)
        {
            return;
        }
        var browserRevision = ++_animationBrowserRevision;
        var authority = _catalogStatusRequest;
        var revision = Volatile.Read(ref _activePreviewRevision);
        var choiceRevision = Volatile.Read(ref _previewRevision);
        var sourceCancellation = _modelSourceCancellation;
        var query = AnimationSourceSearch.Text;
        AnimationSourceSearch.ItemsSource = null;
        AnimationBrowserHint.Visibility = Visibility.Collapsed;
        bool IsCurrent() => _animationBrowserOpen && browserRevision == _animationBrowserRevision &&
            ReferenceEquals(catalog, _animationCatalog) && AnimationSourceSearch.Text == query &&
            IsCurrentAnimationSelection(entry, authority, revision, choiceRevision, sourceCancellation);
        try
        {
            if (!IsCurrent())
            {
                return;
            }
            await _scanJob.RunAsync(token => catalog.Find(entry.Source == ModelSource.Granny2, query, 51, token), candidates =>
            {
                if (!IsCurrent())
                {
                    return;
                }
                AnimationSourceSearch.ItemsSource = candidates.Take(50).ToArray();
                AnimationSourceSearch.IsSuggestionListOpen = candidates.Count != 0;
                AnimationBrowserHint.Visibility = candidates.Count > 50 ? Visibility.Visible : Visibility.Collapsed;
                UiText.Bind(AnimationBrowserHint, TextBlock.TextProperty, "Archive.Animation.Refine");
            }, sourceCancellation);
        }
        catch (OperationCanceledException) when (sourceCancellation.IsCancellationRequested)
        {
            // The original source no longer owns any result or error presentation.
        }
        catch (Exception failure)
        {
            if (IsCurrent())
            {
                AnimationBrowserHint.Visibility = Visibility.Visible;
                UiText.SetValue(AnimationBrowserHint, TextBlock.TextProperty, failure.Message);
            }
        }
    }

    /// <summary>Accepts an exact listed file under the same revision guards as the external picker.</summary>
    /// <param name="sender">The owned source search.</param><param name="args">The selected suggestion, if any.</param>
    private async void AnimationSourceSearch_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        IWindowWorkflowServices? status = null;
        try
        {
            if (_disposed || !_animationBrowserOpen || _animationCatalog is not { } catalog ||
                SelectedRow is not ModelEntry { Source: ModelSource.Granny1 or ModelSource.Granny2 } entry)
            {
                return;
            }
            if (args.ChosenSuggestion is not ModelAnimationCatalog.Candidate candidate)
            {
                AnimationBrowserHint.Visibility = Visibility.Visible;
                UiText.Bind(AnimationBrowserHint, TextBlock.TextProperty, "Archive.Animation.SelectSuggestion");
                return;
            }
            var path = catalog.CapturePath(candidate, entry.Source == ModelSource.Granny2);
            var authority = _catalogStatusRequest;
            var sourceCancellation = _modelSourceCancellation;
            var revision = Volatile.Read(ref _activePreviewRevision);
            var choiceRevision = Interlocked.Increment(ref _previewRevision);
            status = WindowWorkflowContext.CaptureStatus(CaptureSelectionStatus(),
                () => IsCurrentAnimationSelection(entry, authority, revision, choiceRevision, sourceCancellation));
            ResetAnimationBrowser();
            await AcceptAnimationChoiceAsync(entry, path, authority, revision, choiceRevision, status, sourceCancellation);
        }
        catch (Exception failure)
        {
            Report(failure, status);
        }
    }

    /// <summary>Prepares and retires a complete explicit choice before changing the current scene, selection or export.</summary>
    /// <param name="entry">The exact selected model occurrence.</param><param name="path">The explicitly selected physical file.</param>
    /// <param name="authority">Catalog authority captured before yielding.</param><param name="revision">Captured active preview revision.</param>
    /// <param name="choiceRevision">The new explicit choice revision.</param><param name="status">The captured choice failure publisher.</param>
    /// <param name="sourceCancellation">Original source lifetime.</param>
    /// <returns>Completion of selection validation and the normal preview/retained-export preparation.</returns>
    /// <remarks>The existing reader checks actual track compatibility. Failed or canceled reads retain the previous preview;
    /// successful owned in-memory output is handed to presentation without a second decode. The existing auxiliary owner
    /// retains failed reader cleanup and its original source lease. No candidate owns a native renderer or lazy file reads.</remarks>
    private async Task AcceptAnimationChoiceAsync(ModelEntry entry, string path, object authority, long revision,
        long choiceRevision, IWindowWorkflowServices status, CancellationToken sourceCancellation)
    {
        try
        {
            if (!IsCurrentAnimationSelection(entry, authority, revision, choiceRevision, sourceCancellation))
            {
                return;
            }
            var root = _modelRoot;
            var snapshot = root is not null ? Workflow.Workspace.Session.Current : null;
            if (root is not null && (snapshot is null || _folder?.IsCurrent(snapshot) != true ||
                snapshot.CancellationToken != sourceCancellation))
            {
                return;
            }
            var initialAppearance = IsInitialActorCandidate(entry, root);
            var outfit = entry.Source == ModelSource.Granny2 && root is not null &&
                _outfitSelections.TryGetValue(entry, out var selectedOutfit) ? selectedOutfit : null;
            var retainedAppearance = initialAppearance || outfit is not null;
            // Capture the existing root admission before reading, including the external-picker refusal outside BFBB's source.
            var options = retainedAppearance ? CaptureModelReaderOptions(root!, false, path, outfit) : null;
            var request = new ModelPreviewRequest(entry.Source, entry.Path, entry.DisplayName, entry.ChunkId,
                IncludeCollision: CollisionCheckBox.IsChecked == true, AnimationPath: path,
                OmtDirectoryOrdinal: entry.OmtDirectoryOrdinal);
            var mismatch = Workflow.Window.Localization.Language.Catalog.GetString("Models.Animation.GenerationMismatch");
            ModelAnimationPreparation? acceptedPreparation = null;
            AssetBrowserCatalog? acceptedCatalog = null;
            var cachedCatalog = ReferenceEquals(_outfitCatalog?.Source, snapshot?.Source) ? _outfitCatalog : null;
            await _scanJob.RunOnContextAsync(async token =>
            {
                var info = await Task.Run(() => GrannyModelLoader.Inspect(path, token), token);
                if (info.IsGranny2 != (entry.Source == ModelSource.Granny2))
                {
                    throw new InvalidDataException(mismatch);
                }
                token.ThrowIfCancellationRequested();
                var lifetime = retainedAppearance ? new ModelReadLifetime() : null;
                var catalog = cachedCatalog;
                ModelAnimationPreparation? prepared = null;
#pragma warning disable CA2000 // RunOwnedAsync retains the exact owner through preparation and failed cleanup; no old preview owner is canceled here.
                var owner = snapshot is null ? new ModelExportInputOwner()
                    : new ModelExportInputOwner(snapshot.AcquireLease());
#pragma warning restore CA2000
                await _auxiliarySourceCleanup.RunOwnedAsync(async () =>
                {
                    try
                    {
                        ArchiveModelPreviewRequest? retainedRequest = null;
                        if (retainedAppearance)
                        {
                            if (snapshot?.Source is not FolderAssetSource folder)
                            {
                                throw new InvalidOperationException("A retained animation choice requires its original folder source.");
                            }
                            catalog ??= await AssetBrowserCatalog.CreateFolderAsync(folder, token);
                            var input = ModelWorkflow.CreateFileInput(folder, root!, entry.Path);
                            retainedRequest = new ArchiveModelPreviewRequest(catalog, input.Source.Reference,
                                readerOptions: options, readLifetime: lifetime);
                        }
                        prepared = await ModelAnimationPreparation.CreateAsync(request, root,
                            retainedRequest, initialAppearance, token);
                    }
                    finally
                    {
                        if (lifetime is not null)
                        {
                            var resources = new List<IAsyncDisposable>(2);
                            if (lifetime.UnretiredInput is { } input)
                            {
                                resources.Add(input);
                            }
                            if (lifetime.UnretiredCache is { } cache)
                            {
                                resources.Add(cache);
                            }
                            owner.CaptureReturnedResources(resources);
                        }
                    }
                }, owner);
                token.ThrowIfCancellationRequested();
                return (Preparation: prepared!, Catalog: catalog);
            }, current =>
            {
                if (IsCurrentAnimationSelection(entry, authority, revision, choiceRevision, sourceCancellation))
                {
                    acceptedPreparation = current.Preparation;
                    acceptedCatalog = current.Catalog;
                }
            }, sourceCancellation);
            if (acceptedPreparation is null || !IsCurrentAnimationSelection(entry, authority, revision, choiceRevision, sourceCancellation))
            {
                return;
            }
            // Both the complete reader and its cleanup succeeded; stale managed-only results need no native disposal.
            entry.ExplicitAnimationPath = path;
            PopulateAnimations(selectExplicit: true);
            var preview = ShowSelectedAsync(preserveCamera: true, preparedAnimation: acceptedPreparation,
                animationCatalog: acceptedCatalog);
            status = CapturePreviewStatus(Volatile.Read(ref _activePreviewRevision), _modelSourceCancellation);
            await preview;
        }
        catch (Exception failure)
        {
            Report(failure, status);
        }
    }
}
