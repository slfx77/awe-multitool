using Microsoft.UI.Xaml.Controls;
using System.Globalization;
using AweMultitool.Core.Formats.Audio;
using Microsoft.UI.Xaml;

namespace AweMultitool;

/// <summary>The details pane: what the selected sound declares beyond its audio.</summary>
public sealed partial class AudioTab
{
    private void UpdateDetails(AudioRef reference, WaveFile wave)
    {
        UiText.SetValue(DetailsName, TextBlock.TextProperty, reference.Name);
        DetailsFacts.Children.Clear();

        var origin = reference.Origin switch
        {
            AudioOrigin.Recovered => "recovered from free space",
            AudioOrigin.LooseFile => "loose file",
            _ => "live chunk"
        };

        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Source", origin);
        TabChrome.AddFact(
            DetailsFacts,
            reference.Origin == AudioOrigin.LooseFile ? "File" : "Container",
            reference.Origin == AudioOrigin.LooseFile
                ? reference.RelativePath
                : Path.GetFileName(reference.SourcePath));

        if (reference.ChunkId >= 0)
        {
            TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Chunkid", reference.ChunkId.ToString(CultureInfo.CurrentCulture));
        }

        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Format", wave.Format.Describe());
        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Duration", $"{wave.Duration.TotalSeconds:F2}s");

        if (wave.FrameCount > 0)
        {
            TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Frames", wave.FrameCount.ToString("N0", CultureInfo.CurrentCulture));
        }

        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Chunkbytes", reference.Length.ToString("N0", CultureInfo.CurrentCulture));
        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Chunks", string.Join(", ", wave.ChunkOrder));

        UpdateLoopSection(wave);
        UpdateCueSection(wave);
        UpdateCreditsSection(wave);
        UpdateNote(reference, wave);
    }

    private void UpdateLoopSection(WaveFile wave)
    {
        LoopFacts.Children.Clear();
        LoopSection.Visibility = wave.Loops.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var loop in wave.Loops)
        {
            // Both units, because the frames are what the file states and the seconds are what a
            // listener can check against the scrubber.
            var seconds = wave.Format.SampleRate > 0
                ? $" ({loop.Start / (double)wave.Format.SampleRate:F2}s–" +
                  $"{loop.End / (double)wave.Format.SampleRate:F2}s)"
                : "";

            TabChrome.AddLocalizedFact(LoopFacts, "Fact.Region",
                $"{loop.Start:N0}–{loop.End:N0}{seconds}, " +
                $"{(loop.IsInfinite ? "repeats forever" : $"{loop.PlayCount} time(s)")}");
        }
    }

    private void UpdateCueSection(WaveFile wave)
    {
        CueFacts.Children.Clear();
        CueSection.Visibility = wave.Cues.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var cue in wave.Cues)
        {
            var label = string.IsNullOrEmpty(cue.Label) ? $"Cue {cue.Id}" : cue.Label;
            TabChrome.AddFact(CueFacts, label, $"frame {cue.Position:N0}");
        }
    }

    private void UpdateCreditsSection(WaveFile wave)
    {
        CreditsFacts.Children.Clear();
        CreditsSection.Visibility = wave.Info.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var (tag, value) in wave.Info)
        {
            TabChrome.AddFact(CreditsFacts, DescribeTag(tag), value);
        }
    }

    private void UpdateNote(AudioRef reference, WaveFile wave)
    {
        var notes = new List<string>();

        if (reference.Origin == AudioOrigin.Recovered)
        {
            notes.Add(
                "This sound is not in the container's directory. It survives in space the editor " +
                "released without clearing.");
        }

        if (!wave.Format.IsPcm)
        {
            notes.Add($"Encoded as {wave.Format.Tag}, so it cannot be loop-spliced.");
        }

        DetailsNote.Text = string.Join(" ", notes);
        DetailsNote.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Expands the RIFF INFO four-character codes the corpus actually uses.</summary>
    private static string DescribeTag(string tag) => tag switch
    {
        "ICRD" => "Created",
        "IENG" => "Engineer",
        "ISFT" => "Software",
        "ISBJ" => "Subject",
        "INAM" => "Name",
        "IART" => "Artist",
        "ICMT" => "Comment",
        _ => tag
    };
}