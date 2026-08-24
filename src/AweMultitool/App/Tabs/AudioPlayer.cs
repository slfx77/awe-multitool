using System.Security.Cryptography;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace AweMultitool;

/// <summary>
/// Plays one sound at a time from a temporary file, and reports where it has got to.
/// </summary>
/// <remarks>
/// <para>
/// An OMT <c>Wave</c> chunk is a complete RIFF file, so there is nothing to decode: the bytes are
/// sliced out of the container and written straight to disk. Playback then goes through the platform
/// player, which wants a URI rather than a stream.
/// </para>
/// <para>
/// Teardown order is load-bearing. Detaching the handlers, pausing, clearing the source and only then
/// disposing is what releases the file; skipping a step leaves it locked, and the next selection fails
/// to overwrite it.
/// </para>
/// </remarks>
internal sealed class AudioPlayer : IDisposable
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);

    private readonly DispatcherQueue _dispatcher;
    private readonly string _cacheDirectory;
    private readonly Dictionary<string, string> _cache = new(StringComparer.Ordinal);

    private DispatcherTimer? _timer;
    private MediaPlayer? _player;
    private double _volume = 0.8;
    private bool _disposed;

    public AudioPlayer(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        _cacheDirectory = Path.Combine(Path.GetTempPath(), "AweMultitool", "audio-preview");
        Directory.CreateDirectory(_cacheDirectory);
    }

    /// <summary>Raised on the UI thread whenever position, duration or playing state may have moved.</summary>
    public event EventHandler? Progressed;

    /// <summary>Raised on the UI thread when playback could not start.</summary>
    public event EventHandler<string>? Failed;

    public bool IsPlaying =>
        _player?.PlaybackSession.PlaybackState == MediaPlaybackState.Playing;

    public bool HasSound => _player is not null;

    public TimeSpan Position => _player?.PlaybackSession.Position ?? TimeSpan.Zero;

    public TimeSpan Duration
    {
        get
        {
            var natural = _player?.PlaybackSession.NaturalDuration ?? TimeSpan.Zero;
            return natural > TimeSpan.Zero ? natural : TimeSpan.Zero;
        }
    }

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            if (_player is not null)
            {
                _player.Volume = _volume;
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="riff"/> to the preview cache and starts playing it.
    /// </summary>
    /// <param name="key">
    /// Identity of these exact bytes. The same key is served from the file already written, which is
    /// what makes re-selecting a sound instant and keeps the loop and plain renderings apart.
    /// </param>
    public void Play(byte[] riff, string key)
    {
        ArgumentNullException.ThrowIfNull(riff);

        Stop();

        string path;
        try
        {
            path = Materialise(riff, key);
        }
        catch (IOException ex)
        {
            Failed?.Invoke(this, ex.Message);
            return;
        }

        _player = new MediaPlayer
        {
            Source = MediaSource.CreateFromUri(new Uri(path)),
            Volume = _volume,
        };
        _player.MediaEnded += OnMediaEnded;
        _player.MediaFailed += OnMediaFailed;

        _timer = new DispatcherTimer { Interval = Tick };
        _timer.Tick += OnTick;

        _player.Play();
        _timer.Start();
        Progressed?.Invoke(this, EventArgs.Empty);
    }

    public void TogglePause()
    {
        if (_player is null)
        {
            return;
        }

        if (IsPlaying)
        {
            _player.Pause();
            _timer?.Stop();
        }
        else
        {
            _player.Play();
            _timer?.Start();
        }

        Progressed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops playback and releases the file.</summary>
    public void Stop()
    {
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
            _timer = null;
        }

        if (_player is not null)
        {
            _player.MediaEnded -= OnMediaEnded;
            _player.MediaFailed -= OnMediaFailed;
            _player.Pause();
            _player.Source = null;
            _player.Dispose();
            _player = null;
        }

        Progressed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Rewinds to the start without tearing the sound down.</summary>
    public void Rewind()
    {
        if (_player is null)
        {
            return;
        }

        _player.Pause();
        _player.PlaybackSession.Position = TimeSpan.Zero;
        _timer?.Stop();
        Progressed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Seeks to a fraction of the whole, as a scrubber reports it.</summary>
    public void Seek(double fraction)
    {
        if (_player is null)
        {
            return;
        }

        var duration = Duration;
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        _player.PlaybackSession.Position = duration * Math.Clamp(fraction, 0, 1);
        Progressed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();

        // The cache is this session's alone, so leaving it behind would accumulate across runs.
        try
        {
            if (Directory.Exists(_cacheDirectory))
            {
                Directory.Delete(_cacheDirectory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file the player has not finished releasing is not worth failing shutdown over.
        }
    }

    private string Materialise(byte[] riff, string key)
    {
        if (_cache.TryGetValue(key, out var existing) && File.Exists(existing))
        {
            return existing;
        }

        // The key holds a container path and offsets, so hash it rather than trying to make it a
        // legal file name.
        var stamp = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..16];
        var path = Path.Combine(_cacheDirectory, stamp + ".wav");
        File.WriteAllBytes(path, riff);
        _cache[key] = path;
        return path;
    }

    private void OnTick(object? sender, object e) => Progressed?.Invoke(this, EventArgs.Empty);

    private void OnMediaEnded(MediaPlayer sender, object args) =>
        _dispatcher.TryEnqueue(() =>
        {
            _timer?.Stop();
            Progressed?.Invoke(this, EventArgs.Empty);
        });

    private void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
        _dispatcher.TryEnqueue(() =>
        {
            _timer?.Stop();
            Failed?.Invoke(this, args.ErrorMessage);
            Progressed?.Invoke(this, EventArgs.Empty);
        });
}
