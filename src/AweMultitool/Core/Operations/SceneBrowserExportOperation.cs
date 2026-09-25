// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Routes captured browser inputs to the existing scene and chapter handlers without another job or publication owner.</summary>
internal sealed class SceneBrowserExportOperation : IExecutableOperation<SceneBrowserExportRequest, bool>
{
    private readonly SceneExportOperation _scenes = new();
    private readonly SceneRecordExportOperation _chapters = new();

    /// <summary>Delegates the original request and token without reinterpreting results or checking cancellation after publication.</summary>
    /// <param name="request">One captured scene request or already parsed chapter text request.</param>
    /// <param name="cancellationToken">The existing job lifetime forwarded unchanged to its selected handler.</param>
    /// <returns>The delegated handler's unchanged write result and failures.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    public Task<bool> ExecuteAsync(SceneBrowserExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.SceneRequest is { } scene
            ? _scenes.ExecuteAsync(scene, cancellationToken)
            : _chapters.ExecuteAsync(request.ChapterRequest!, cancellationToken);
    }
}
