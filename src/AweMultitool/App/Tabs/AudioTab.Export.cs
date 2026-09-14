using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Omt;
using Microsoft.UI.Xaml;
using Microsoft.Win32.SafeHandles;

namespace AweMultitool;

/// <summary>
///     The export pane. Sounds are written through <see cref="OmtAssetWriter" />, so container and loose
///     output trees match what the <c>audio</c> verb produces.
/// </summary>
public sealed partial class AudioTab
{
    private void SetExportEnabled(bool enabled)
    {
        ExportSelectedButton.IsEnabled = enabled;
        ExportContainerButton.IsEnabled = enabled;
    }

    /// <summary>Exports the captured sound selection and reports failures under its initiating source authority.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            if (_selected is null)
            {
                return;
            }

            await ExportAsync([_selected]);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(AudioTab), ex);
        }
    }

    /// <summary>Exports the captured audio container while retaining the initiating source for failure presentation.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportContainer_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            if (_selected is null)
            {
                return;
            }

            var container = _selected.Origin == AudioOrigin.LooseFile
                ? _catalogue.FirstOrDefault(source => source.IsLooseFiles)
                : _catalogue.FirstOrDefault(source => string.Equals(
                    source.Path, _selected.SourcePath, StringComparison.OrdinalIgnoreCase));

            if (container is not null)
            {
                await ExportAsync(container.Live);
            }
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(AudioTab), ex);
        }
    }

    /// <summary>Exports the indexed sounds through the existing job and retains source authority across the output picker.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            await ExportAsync([.. _catalogue.SelectMany(source => source.Live)]);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(AudioTab), ex);
        }
    }

    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export.Cancel();

    private async Task ExportAsync(IReadOnlyList<AudioRef> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        // A folder picker cannot itself be cancelled. Remember which catalogue opened it so an
        // old-root export cannot begin after a shared-folder change while the picker was visible.
        var rootGeneration = Volatile.Read(ref _rootGeneration);
        var folder = await Workflow.Window.PickFolderAsync();
        if (folder is null || _disposed || Workflow.IsClosing || rootGeneration != Volatile.Read(ref _rootGeneration))
        {
            return;
        }

        // Grouped by backing file so a run reads each .omt once instead of reopening it per sound.
        // Loose paths carry their source-tree identity, so repeated dialogue names remain distinct.
        var ordered = items
            .OrderBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Offset)
            .ToList();
        var containerNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var takenContainerNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "loose" };
        foreach (var sourcePath in ordered
                     .Where(item => item.Origin != AudioOrigin.LooseFile)
                     .Select(item => item.SourcePath)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            containerNames.Add(
                sourcePath, AudioExportLayout.ContainerName(sourcePath, takenContainerNames));
        }

        CancelExportButton.Visibility = Visibility.Visible;
        try
        {
            using var reader = new ContainerReader();
            var looseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var soundNames = new Dictionary<string, HashSet<string>>(
                StringComparer.OrdinalIgnoreCase);
            await _export.RunAsync(
                ordered,
                "sound",
                (item, _) => WriteOne(
                    reader, folder, item, looseNames, containerNames, soundNames));
        }
        finally
        {
            if (!_export.IsRunning)
            {
                CancelExportButton.Visibility = Visibility.Collapsed;
            }

            if (rootGeneration != Volatile.Read(ref _rootGeneration))
            {
                ExportProgress.Visibility = Visibility.Collapsed;
                ExportStatus.Text = "";
            }
        }
    }

    private static bool WriteOne(
        ContainerReader reader,
        string folder,
        AudioRef item,
        HashSet<string> looseNames,
        Dictionary<string, string> containerNames,
        Dictionary<string, HashSet<string>> soundNames)
    {
        string directory;
        string name;
        if (item.Origin == AudioOrigin.LooseFile)
        {
            directory = Path.Combine(folder, "loose");
            name = AudioExportLayout.LooseName(item, looseNames);
        }
        else
        {
            directory = Path.Combine(folder, containerNames[item.SourcePath]);
            if (item.Origin == AudioOrigin.Recovered)
            {
                directory = Path.Combine(directory, "recovered");
            }

            // Live and recovered sounds write to different directories, so each needs its own
            // collision namespace. Reserve the already-sanitised destination identity before the
            // writer sees it; distinct metadata such as CON/_CON or bad?/bad* can otherwise map to
            // the same portable filename and silently overwrite.
            var scope = $"{item.SourcePath}|{(int)item.Origin}";
            if (!soundNames.TryGetValue(scope, out var taken))
            {
                taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                soundNames.Add(scope, taken);
            }

            name = AudioExportLayout.SoundName(item.Name, taken);
        }

        var bytes = reader.Read(item.SourcePath, item.Offset, item.Length);
        OmtAssetWriter.WriteWave(bytes, name, directory);
        return true;
    }

    /// <summary>
    ///     Keeps one backing file open across a run of sounds drawn from it.
    /// </summary>
    /// <remarks>
    ///     Exporting all 875 sounds without this reopens containers 875 times; with it, 42 times.
    /// </remarks>
    private sealed class ContainerReader : IDisposable
    {
        private SafeFileHandle? _handle;
        private string? _path;

        public byte[] Read(string path, int offset, int length)
        {
            if (!string.Equals(_path, path, StringComparison.OrdinalIgnoreCase))
            {
                _handle?.Dispose();
                _handle = File.OpenHandle(path);
                _path = path;
            }

            return AudioPayloadReader.ReadExactly(_handle!, offset, length);
        }

        public void Dispose()
        {
            _handle?.Dispose();
            _handle = null;
        }
    }
}