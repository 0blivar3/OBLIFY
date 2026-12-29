using LibVLCSharp.Shared;
using OBLIFY.Core.Interfaces;
using OBLIFY.Core.Models;

namespace OBLIFY.Infrastructure.Audio;

/// <summary>
/// Audio-only LibVLC adapter. The UI and domain layers depend only on IAudioEngine.
/// </summary>
public sealed class LibVlcAudioEngine : IAudioEngine, IDisposable
{
    private readonly LibVLC _libVlc;
    private readonly MediaPlayer _mediaPlayer;
    private Media? _currentMedia;
    private bool _disposed;

    public event Action<TimeSpan>? PositionChanged;
    public event Action<TimeSpan>? DurationChanged;
    public event Action<string>? PlaybackError;
    public event EventHandler? EndReached;

    public bool IsPlaying => _mediaPlayer.IsPlaying;
    public TimeSpan Position => TimeSpan.FromMilliseconds(Math.Max(0, _mediaPlayer.Time));
    public TimeSpan Duration => TimeSpan.FromMilliseconds(Math.Max(0, _mediaPlayer.Length));
    public float Volume => Math.Clamp(_mediaPlayer.Volume / 100f, 0f, 1f);

    public LibVlcAudioEngine()
    {
        LibVLCSharp.Shared.Core.Initialize();
        _libVlc = new LibVLC("--no-video", "--quiet");
        _mediaPlayer = new MediaPlayer(_libVlc);
        _mediaPlayer.TimeChanged += OnTimeChanged;
        _mediaPlayer.LengthChanged += OnLengthChanged;
        _mediaPlayer.EndReached += OnEndReached;
        _mediaPlayer.EncounteredError += OnEncounteredError;
    }

    public Task PlayAsync(Track track, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(track);
        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(track.FilePath))
        {
            var message = $"Audio file was not found: {track.FilePath}";
            PlaybackError?.Invoke(message);
            throw new FileNotFoundException(message, track.FilePath);
        }

        Media? media = null;
        try
        {
            media = new Media(_libVlc, track.FilePath, FromType.FromPath);
            if (!_mediaPlayer.Play(media))
                throw new InvalidOperationException($"LibVLC could not start playback: {track.FilePath}");

            var previousMedia = _currentMedia;
            _currentMedia = media;
            media = null;
            previousMedia?.Dispose();
        }
        catch (Exception exception)
        {
            media?.Dispose();
            PlaybackError?.Invoke(exception.Message);
            throw;
        }

        return Task.CompletedTask;
    }

    public Task PauseAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        _mediaPlayer.SetPause(true);
        return Task.CompletedTask;
    }

    public Task ResumeAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        _mediaPlayer.SetPause(false);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        _mediaPlayer.Stop();
        _currentMedia?.Dispose();
        _currentMedia = null;
        return Task.CompletedTask;
    }

    public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        if (position < TimeSpan.Zero)
            position = TimeSpan.Zero;

        var duration = Duration;
        if (duration > TimeSpan.Zero && position > duration)
            position = duration;

        _mediaPlayer.Time = (long)position.TotalMilliseconds;
        return Task.CompletedTask;
    }

    public Task SetVolumeAsync(float volume, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        if (float.IsNaN(volume) || float.IsInfinity(volume))
            throw new ArgumentOutOfRangeException(nameof(volume), "Volume must be a finite value between 0 and 1.");

        _mediaPlayer.Volume = (int)Math.Round(Math.Clamp(volume, 0f, 1f) * 100);
        return Task.CompletedTask;
    }

    private void OnTimeChanged(object? sender, MediaPlayerTimeChangedEventArgs args) =>
        PositionChanged?.Invoke(TimeSpan.FromMilliseconds(Math.Max(0, args.Time)));

    private void OnLengthChanged(object? sender, MediaPlayerLengthChangedEventArgs args) =>
        DurationChanged?.Invoke(TimeSpan.FromMilliseconds(Math.Max(0, args.Length)));

    private void OnEndReached(object? sender, EventArgs args) => EndReached?.Invoke(this, EventArgs.Empty);

    private void OnEncounteredError(object? sender, EventArgs args) =>
        PlaybackError?.Invoke("LibVLC encountered an error while decoding or playing the audio file.");

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return ValueTask.CompletedTask;

        _disposed = true;
        _mediaPlayer.TimeChanged -= OnTimeChanged;
        _mediaPlayer.LengthChanged -= OnLengthChanged;
        _mediaPlayer.EndReached -= OnEndReached;
        _mediaPlayer.EncounteredError -= OnEncounteredError;
        _mediaPlayer.Stop();
        _mediaPlayer.Dispose();
        _currentMedia?.Dispose();
        _currentMedia = null;
        _libVlc.Dispose();
        return ValueTask.CompletedTask;
    }
}
