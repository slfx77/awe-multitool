using AweMultitool.Core.Formats.Script;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Playback;

namespace AweMultitool.Core.Operations;

/// <summary>Verifies and streams original voice bytes for both native preview and portable CLI export.</summary>
internal sealed class DialogueAudioOperation : IExecutableOperation<DialogueAudioRequest, DialogueAudioResult>
{
    /// <summary>Publishes only the exact recorded voice through Shared's bounded, verified file writer.</summary>
    /// <param name="request">A resolved voice and optional permanent destination; existing exports are refused.</param>
    /// <param name="cancellationToken">Cancels source reads and temporary writes before publication.</param>
    /// <returns>A caller-owned preview result or a permanent export result with no deletion ownership.</returns>
    /// <exception cref="IOException">The source changed, copying failed, or the output already exists.</exception>
    /// <exception cref="OperationCanceledException">Preparation was canceled before publication.</exception>
    public async Task<DialogueAudioResult> ExecuteAsync(DialogueAudioRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var source = DialogueAudioResolver.OpenAudioSource(request.Candidate, cancellationToken);
        try
        {
            if (request.Destination is null)
            {
                var prepared = await PreparedMediaFile.CreateAsync(source, ".wav", request.Candidate.Audio.Length,
                    request.Candidate.Sha256, cancellationToken).ConfigureAwait(false);
                return new DialogueAudioResult(prepared.FilePath, prepared);
            }
            var destination = Path.GetFullPath(request.Destination);
            await StagedStreamExport.WriteVerifiedAsync(source, destination, request.Candidate.Audio.Length,
                request.Candidate.Sha256, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new DialogueAudioResult(destination);
        }
        catch (InvalidDataException failure)
        {
            throw new IOException("The audio file changed after resolution. Refresh the source.", failure);
        }
    }
}
