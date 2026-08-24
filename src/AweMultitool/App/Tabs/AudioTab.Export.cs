using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Omt;
using Microsoft.UI.Xaml;
using Microsoft.Win32.SafeHandles;

namespace AweMultitool;

/// <summary>
/// The export pane. Sounds are written through <see cref="OmtAssetWriter"/>, so the tree matches what
/// the <c>audio</c> verb produces.
/// </summary>
public sealed partial class AudioTab
{
    private void SetExportEnabled(bool enabled)
    {
        ExportSelectedButton.IsEnabled = enabled;
        ExportContainerButton.IsEnabled = enabled;
    }

    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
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
            TabChrome.Report(nameof(AudioTab), ex);
        }
    }

    private async void ExportContainer_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_selected is null)
            {
                return;
            }

            var container = _catalogue.FirstOrDefault(source =>
                string.Equals(source.Path, _selected.SourcePath, StringComparison.OrdinalIgnoreCase));

            if (container is not null)
            {
                await ExportAsync(container.Live);
            }
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(AudioTab), ex);
        }
    }

    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await ExportAsync([.. _catalogue.SelectMany(source => source.Live)]);
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(AudioTab), ex);
        }
    }

    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export.Cancel();

    private async Task ExportAsync(IReadOnlyList<AudioRef> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var folder = await TabChrome.PickFolderAsync();
        if (folder is null)
        {
            return;
        }

        // Grouped by container so a run reads each .omt once instead of reopening it per sound, and
        // so names that repeat across containers cannot overwrite one another.
        var ordered = items
            .OrderBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Offset)
            .ToList();

        CancelExportButton.Visibility = Visibility.Visible;
        try
        {
            using var reader = new ContainerReader();
            await _export.RunAsync(ordered, "sound", (item, _) =>
            {
                var directory = Path.Combine(
                    folder, Path.GetFileNameWithoutExtension(item.SourcePath));

                if (item.Origin == AudioOrigin.Recovered)
                {
                    directory = Path.Combine(directory, "recovered");
                }

                var bytes = reader.Read(item.SourcePath, item.Offset, item.Length);
                OmtAssetWriter.WriteWave(bytes, item.Name, directory);
                return true;
            });
        }
        finally
        {
            CancelExportButton.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>
    /// Keeps one container open across a run of sounds drawn from it.
    /// </summary>
    /// <remarks>
    /// Exporting all 875 sounds without this reopens containers 875 times; with it, 42 times.
    /// </remarks>
    private sealed class ContainerReader : IDisposable
    {
        private string? _path;
        private SafeFileHandle? _handle;

        public byte[] Read(string path, int offset, int length)
        {
            if (!string.Equals(_path, path, StringComparison.OrdinalIgnoreCase))
            {
                _handle?.Dispose();
                _handle = File.OpenHandle(path);
                _path = path;
            }

            var bytes = new byte[length];
            RandomAccess.Read(_handle!, bytes, offset);
            return bytes;
        }

        public void Dispose()
        {
            _handle?.Dispose();
            _handle = null;
        }
    }
}
