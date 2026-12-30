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
    private Track? _currentTrack;
    private string? _selectedAudioOutputDeviceId;
    private readonly SemaphoreSlim _recoveryGate = new(1, 1);
    private CancellationTokenSource? _deviceMonitorCancellation;
    private bool _isPaused;
    private bool _disposed;
    private readonly bool _useWasapiExclusive;

    public event Action<TimeSpan>? PositionChanged;
    public event Action<TimeSpan>? DurationChanged;
    public event Action<string>? PlaybackError;
    public event EventHandler? EndReached;
    public event Action<string>? AudioOutputRecovered;
    public string? SelectedAudioOutputDeviceId => _selectedAudioOutputDeviceId;

    public bool IsPlaying => _mediaPlayer.IsPlaying;
    public TimeSpan Position => TimeSpan.FromMilliseconds(Math.Max(0, _mediaPlayer.Time));
    public TimeSpan Duration => TimeSpan.FromMilliseconds(Math.Max(0, _mediaPlayer.Length));
    // WASAPI exclusive mode keeps the Windows shared mixer out of the playback path.
    // Software volume is intentionally fixed at unity in this mode.
    public float Volume => _useWasapiExclusive
        ? 1f
        : Math.Clamp(_mediaPlayer.Volume / 100f, 0f, 1f);

    public LibVlcAudioEngine() : this(new AudioOutputPreferences()) { }

    public LibVlcAudioEngine(AudioOutputPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        _useWasapiExclusive = OperatingSystem.IsWindows() && preferences.UseWasapiExclusive;
        LibVLCSharp.Shared.Core.Initialize();
        // Keep LibVLC's audio processing chain disabled. In WASAPI Exclusive mode,
        // the Windows shared mixer is also bypassed; the output device must support
        // the source format for true bit-perfect playback.
        _libVlc = _useWasapiExclusive
            ? new LibVLC("--no-video", "--quiet", "--no-audio-filter", "--aout=wasapi", "--wasapi-exclusive")
            : new LibVLC("--no-video", "--quiet", "--no-audio-filter");
        _mediaPlayer = new MediaPlayer(_libVlc);
        if (_useWasapiExclusive)
            _mediaPlayer.Volume = 100;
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
            _currentTrack = track;
            _isPaused = false;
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
        _isPaused = true;
        return Task.CompletedTask;
    }

    public Task ResumeAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        _mediaPlayer.SetPause(false);
        _isPaused = false;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        _mediaPlayer.Stop();
        _currentMedia?.Dispose();
        _currentMedia = null;
        _currentTrack = null;
        _isPaused = false;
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

        _mediaPlayer.Volume = _useWasapiExclusive
            ? 100
            : (int)Math.Round(Math.Clamp(volume, 0f, 1f) * 100);
        return Task.CompletedTask;
    }


    public IReadOnlyList<AudioOutputDeviceInfo> GetAudioOutputDevices()
    {
        ThrowIfDisposed();
        try
        {
            return _mediaPlayer.AudioOutputDeviceEnum
                .Where(device => !string.IsNullOrWhiteSpace(device.DeviceIdentifier))
                .Select(device => new AudioOutputDeviceInfo(
                    device.DeviceIdentifier,
                    string.IsNullOrWhiteSpace(device.Description) ? device.DeviceIdentifier : device.Description))
                .GroupBy(device => device.Id, StringComparer.Ordinal)
                .Select(group => group.First())
                .OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }
        catch
        {
            // Some LibVLC audio backends do not support device enumeration.
            return [];
        }
    }

    public Task<bool> SetAudioOutputDeviceAsync(string? deviceId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(deviceId))
        {
            _mediaPlayer.SetOutputDevice(null!);
            _selectedAudioOutputDeviceId = null;
            StopDeviceMonitor();
            return Task.FromResult(true);
        }

        var device = GetAudioOutputDevices().FirstOrDefault(item =>
            string.Equals(item.Id, deviceId, StringComparison.Ordinal));
        if (device is null)
            return Task.FromResult(false);

        _mediaPlayer.SetOutputDevice(device.Id);
        _selectedAudioOutputDeviceId = device.Id;
        StartDeviceMonitor();
        return Task.FromResult(true);
    }


    private void StartDeviceMonitor()
    {
        StopDeviceMonitor();
        var cancellation = new CancellationTokenSource();
        _deviceMonitorCancellation = cancellation;
        _ = MonitorSelectedDeviceAsync(cancellation.Token);
    }

    private void StopDeviceMonitor()
    {
        var cancellation = Interlocked.Exchange(ref _deviceMonitorCancellation, null);
        if (cancellation is null)
            return;
        cancellation.Cancel();
        cancellation.Dispose();
    }

    private async Task MonitorSelectedDeviceAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                var selected = _selectedAudioOutputDeviceId;
                if (selected is null)
                    return;

                var available = GetAudioOutputDevices();
                // An empty list can mean that this LibVLC backend cannot enumerate devices.
                if (available.Count > 0 && !available.Any(device =>
                        string.Equals(device.Id, selected, StringComparison.Ordinal)))
                {
                    await HandleEncounteredErrorAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            PlaybackError?.Invoke($"Could not monitor audio output availability: {exception.Message}");
        }
    }

    private async Task HandleEncounteredErrorAsync()
    {
        try
        {
            await _recoveryGate.WaitAsync();
            try
            {
                var track = _currentTrack;
                var selectedDevice = _selectedAudioOutputDeviceId;
                if (selectedDevice is null)
                {
                    if (track is not null)
                        PlaybackError?.Invoke("LibVLC encountered an error while decoding or playing the audio file.");
                    return;
                }

                var availableDevices = GetAudioOutputDevices();
                if (availableDevices.Count == 0 || availableDevices.Any(device => string.Equals(
                        device.Id, selectedDevice, StringComparison.Ordinal)))
                {
                    PlaybackError?.Invoke("LibVLC encountered an error while decoding or playing the audio file.");
                    return;
                }

                if (track is null)
                {
                    _mediaPlayer.SetOutputDevice(null!);
                    _selectedAudioOutputDeviceId = null;
                    StopDeviceMonitor();
                    AudioOutputRecovered?.Invoke(
                        "The selected audio device became unavailable. The system default output is now selected.");
                    return;
                }

                var position = Position;
                var wasPaused = _isPaused;
                try
                {
                    _mediaPlayer.Stop();
                    _currentMedia?.Dispose();
                    _currentMedia = null;
                    _mediaPlayer.SetOutputDevice(null!);
                    _selectedAudioOutputDeviceId = null;
                    StopDeviceMonitor();

                    var media = new Media(_libVlc, track.FilePath, FromType.FromPath);
                    if (!_mediaPlayer.Play(media))
                    {
                        media.Dispose();
                        throw new InvalidOperationException("LibVLC could not restart playback using the system default output.");
                    }

                    _currentMedia = media;
                    _currentTrack = track;
                    _mediaPlayer.Time = (long)Math.Max(0, position.TotalMilliseconds);
                    if (wasPaused)
                        _mediaPlayer.SetPause(true);

                    AudioOutputRecovered?.Invoke(
                        "The selected audio device became unavailable. Playback was restored using the system default output.");
                }
                catch (Exception recoveryException)
                {
                    PlaybackError?.Invoke($"Audio output recovery failed: {recoveryException.Message}");
                }
            }
            finally
            {
                _recoveryGate.Release();
            }
        }
        catch (Exception exception)
        {
            PlaybackError?.Invoke($"Audio output recovery failed: {exception.Message}");
        }
    }

    private void OnTimeChanged(object? sender, MediaPlayerTimeChangedEventArgs args) =>
        PositionChanged?.Invoke(TimeSpan.FromMilliseconds(Math.Max(0, args.Time)));

    private void OnLengthChanged(object? sender, MediaPlayerLengthChangedEventArgs args) =>
        DurationChanged?.Invoke(TimeSpan.FromMilliseconds(Math.Max(0, args.Length)));

    private void OnEndReached(object? sender, EventArgs args) => EndReached?.Invoke(this, EventArgs.Empty);

    private void OnEncounteredError(object? sender, EventArgs args) =>
        _ = HandleEncounteredErrorAsync();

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
        StopDeviceMonitor();
        _mediaPlayer.Stop();
        _mediaPlayer.Dispose();
        _currentMedia?.Dispose();
        _currentMedia = null;
        _currentTrack = null;
        _libVlc.Dispose();
        return ValueTask.CompletedTask;
    }
}
