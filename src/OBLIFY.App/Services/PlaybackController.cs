using System.Diagnostics;
using Microsoft.Extensions.Logging;
using OBLIFY.Core.Enums;
using OBLIFY.Core.Interfaces;
using OBLIFY.Core.Models;
using OBLIFY.Core.Playback;

namespace OBLIFY.App.Services;

/// <summary>Coordinates playback, records active listening time and persists recoverable player state.</summary>
public sealed class PlaybackController : IAsyncDisposable, IDisposable
{
    private readonly IAudioEngine _audioEngine;
    private readonly ILogger<PlaybackController> _logger;
    private readonly UserMusicDataService _userMusicData;
    private readonly SemaphoreSlim _transitionGate = new(1, 1);
    private readonly Stopwatch _listeningClock = new();
    private long _playbackGeneration;
    private long _lastPeriodicSaveTimestamp;
    private long _lastUiPositionTimestamp;
    private Track? _sessionTrack;
    private DateTimeOffset _sessionStartedAtUtc;
    private TimeSpan _sessionListened;
    private TimeSpan? _pendingRestorePosition;
    private bool _disposed;

    public PlaybackQueue Queue { get; }
    public event Action<Track?>? CurrentTrackChanged;
    public event Action? QueueChanged;
    public event Action? ListeningHistoryChanged;
    public event Action<string>? PlaybackError;
    public event Action<string>? AudioOutputRecovered;
    public event Action? AudioOutputDeviceChanged;
    public string? SelectedAudioOutputDeviceId => _audioEngine.SelectedAudioOutputDeviceId;
    public TimeSpan Position => _audioEngine.Position;
    public TimeSpan Duration => _audioEngine.Duration;
    public event Action? PlaybackPositionChanged;
    public event Action? PlaybackDurationChanged;
    public IReadOnlyList<AudioOutputDeviceInfo> GetAudioOutputDevices() => _audioEngine.GetAudioOutputDevices();

    public PlaybackController(IAudioEngine audioEngine, PlaybackQueue queue,
        ILogger<PlaybackController> logger, UserMusicDataService userMusicData)
    {
        _audioEngine = audioEngine;
        Queue = queue;
        _logger = logger;
        _userMusicData = userMusicData;
        _audioEngine.EndReached += OnEndReached;
        _audioEngine.PlaybackError += OnPlaybackError;
        _audioEngine.PositionChanged += OnPositionChanged;
        _audioEngine.DurationChanged += OnDurationChanged;
        _audioEngine.AudioOutputRecovered += OnAudioOutputRecovered;
    }

    public Task PlayAsync(Track track, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        return PlayQueueAsync([track], cancellationToken: cancellationToken);
    }

    public async Task PlayQueueAsync(IEnumerable<Track> tracks, int startIndex = 0,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(tracks);
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            await FinishListeningSessionAsync(false, cancellationToken);
            Interlocked.Increment(ref _playbackGeneration);
            Queue.Replace(tracks, startIndex);
            QueueChanged?.Invoke();
            await StartCurrentAsync(cancellationToken);
            await SaveStateCoreAsync(cancellationToken);
        }
        finally { _transitionGate.Release(); }
    }

    public async Task PauseAsync(CancellationToken cancellationToken = default)
    {
        await _audioEngine.PauseAsync(cancellationToken);
        _listeningClock.Stop();
        await SaveStateAsync(cancellationToken);
    }

    public async Task ResumeAsync(CancellationToken cancellationToken = default)
    {
        if (_sessionTrack is null && Queue.Current is not null)
        {
            await StartCurrentAsync(cancellationToken);
            if (_pendingRestorePosition is TimeSpan restoredPosition)
            {
                await _audioEngine.SeekAsync(restoredPosition, cancellationToken);
                _pendingRestorePosition = null;
            }
            return;
        }
        await _audioEngine.ResumeAsync(cancellationToken);
        if (_sessionTrack is not null) _listeningClock.Start();
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            await FinishListeningSessionAsync(false, cancellationToken);
            Interlocked.Increment(ref _playbackGeneration);
            await _audioEngine.StopAsync(cancellationToken);
            CurrentTrackChanged?.Invoke(null);
            await SaveStateCoreAsync(cancellationToken);
        }
        finally { _transitionGate.Release(); }
    }

    public async Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default)
    {
        await _audioEngine.SeekAsync(position, cancellationToken);
        PlaybackPositionChanged?.Invoke();
    }

    public async Task SetVolumeAsync(float volume, CancellationToken cancellationToken = default)
    {
        await _audioEngine.SetVolumeAsync(volume, cancellationToken);
        await SaveStateAsync(cancellationToken);
    }

    public async Task NextAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            await FinishListeningSessionAsync(false, cancellationToken);
            Interlocked.Increment(ref _playbackGeneration);
            if (Queue.Next() is not null) await StartCurrentAsync(cancellationToken);
            QueueChanged?.Invoke();
            await SaveStateCoreAsync(cancellationToken);
        }
        finally { _transitionGate.Release(); }
    }

    public async Task PreviousAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            await FinishListeningSessionAsync(false, cancellationToken);
            Interlocked.Increment(ref _playbackGeneration);
            if (Queue.Previous() is not null) await StartCurrentAsync(cancellationToken);
            QueueChanged?.Invoke();
            await SaveStateCoreAsync(cancellationToken);
        }
        finally { _transitionGate.Release(); }
    }

    public async Task EnqueueAsync(Track track, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(track);
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            var shouldStart = Queue.Current is null;
            Queue.Enqueue(track);
            if (shouldStart)
            {
                Interlocked.Increment(ref _playbackGeneration);
                await StartCurrentAsync(cancellationToken);
            }
            QueueChanged?.Invoke();
            await SaveStateCoreAsync(cancellationToken);
        }
        finally { _transitionGate.Release(); }
    }

    public async Task EnqueueRangeAsync(IEnumerable<Track> tracks, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(tracks);
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            var shouldStart = Queue.Current is null;
            Queue.EnqueueRange(tracks);
            if (shouldStart && Queue.Current is not null)
            {
                Interlocked.Increment(ref _playbackGeneration);
                await StartCurrentAsync(cancellationToken);
            }
            QueueChanged?.Invoke();
            await SaveStateCoreAsync(cancellationToken);
        }
        finally { _transitionGate.Release(); }
    }

    public async Task RemoveFromQueueAsync(int index, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            var wasCurrent = index == Queue.CurrentIndex;
            if (wasCurrent) await FinishListeningSessionAsync(false, cancellationToken);
            if (Queue.RemoveAt(index) is null) return;
            QueueChanged?.Invoke();
            if (wasCurrent)
            {
                Interlocked.Increment(ref _playbackGeneration);
                if (Queue.Current is not null) await StartCurrentAsync(cancellationToken);
                else
                {
                    await _audioEngine.StopAsync(cancellationToken);
                    CurrentTrackChanged?.Invoke(null);
                }
            }
            await SaveStateCoreAsync(cancellationToken);
        }
        finally { _transitionGate.Release(); }
    }

    public bool MoveQueueItem(int oldIndex, int newIndex)
    {
        ThrowIfDisposed();
        var moved = Queue.Move(oldIndex, newIndex);
        if (moved)
        {
            QueueChanged?.Invoke();
            _ = SaveStateAsync();
        }
        return moved;
    }

    public async Task ClearQueueAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            await FinishListeningSessionAsync(false, cancellationToken);
            Interlocked.Increment(ref _playbackGeneration);
            Queue.Clear();
            await _audioEngine.StopAsync(cancellationToken);
            CurrentTrackChanged?.Invoke(null);
            QueueChanged?.Invoke();
            await SaveStateCoreAsync(cancellationToken);
        }
        finally { _transitionGate.Release(); }
    }

    public void SetShuffle(bool enabled)
    {
        Queue.ShuffleEnabled = enabled;
        _ = SaveStateAsync();
    }

    public void SetRepeatMode(PlaybackRepeatMode mode)
    {
        Queue.RepeatMode = mode;
        _ = SaveStateAsync();
    }

    /// <summary>Restores queue and controls but deliberately does not start audio.</summary>
    public async Task RestoreStateAsync(IEnumerable<Track> availableTracks, PersistedPlayerState state,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(availableTracks);
        ArgumentNullException.ThrowIfNull(state);
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            var byId = availableTracks.GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First());
            var ids = UserMusicDataService.DeserializeQueueIds(state.QueueTrackIdsJson);
            var restoredQueue = ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            var currentIndex = state.CurrentQueueIndex >= 0 && state.CurrentQueueIndex < restoredQueue.Count
                && (state.CurrentTrackId is null || restoredQueue[state.CurrentQueueIndex].Id == state.CurrentTrackId)
                    ? state.CurrentQueueIndex
                    : state.CurrentTrackId is Guid currentId ? restoredQueue.FindIndex(x => x.Id == currentId) : -1;
            if (currentIndex < 0 && restoredQueue.Count > 0) currentIndex = 0;

            Queue.Replace(restoredQueue, currentIndex);
            Queue.ShuffleEnabled = state.ShuffleEnabled;
            Queue.RepeatMode = Enum.IsDefined(typeof(PlaybackRepeatMode), state.RepeatMode)
                ? (PlaybackRepeatMode)state.RepeatMode : PlaybackRepeatMode.Off;
            if (!string.IsNullOrWhiteSpace(state.AudioOutputDeviceId))
            {
                var restoredDevice = await _audioEngine.SetAudioOutputDeviceAsync(state.AudioOutputDeviceId, cancellationToken);
                if (!restoredDevice)
                    _logger.LogWarning("Saved audio output device {DeviceId} is no longer available; using the system default.", state.AudioOutputDeviceId);
            }
            await _audioEngine.SetVolumeAsync((float)(Math.Clamp(state.VolumePercent, 0, 100) / 100d), cancellationToken);
            _pendingRestorePosition = TimeSpan.FromMilliseconds(Math.Max(0, state.PositionMilliseconds));
            CurrentTrackChanged?.Invoke(Queue.Current);
            QueueChanged?.Invoke();
        }
        finally { _transitionGate.Release(); }
    }


    public async Task<bool> SetAudioOutputDeviceAsync(string? deviceId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            var changed = await _audioEngine.SetAudioOutputDeviceAsync(deviceId, cancellationToken);
            if (!changed)
                return false;

            await SaveStateCoreAsync(cancellationToken);
            AudioOutputDeviceChanged?.Invoke();
            return true;
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    private void OnAudioOutputRecovered(string message)
    {
        _logger.LogWarning("{AudioOutputRecoveryMessage}", message);
        AudioOutputRecovered?.Invoke(message);
        _ = SaveStateAsync();
    }

    public async Task SaveStateAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) return;
        await _transitionGate.WaitAsync(cancellationToken);
        try { await SaveStateCoreAsync(cancellationToken); }
        finally { _transitionGate.Release(); }
    }

    private async Task SaveStateCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _userMusicData.SavePlayerStateAsync(Queue.Tracks.Select(x => x.Id), Queue.Current?.Id, Queue.CurrentIndex,
                _pendingRestorePosition ?? _audioEngine.Position, _audioEngine.Volume * 100, Queue.ShuffleEnabled, (int)Queue.RepeatMode,
                cancellationToken, _audioEngine.SelectedAudioOutputDeviceId);
        }
        catch (Exception exception) { _logger.LogWarning(exception, "Could not persist player state."); }
    }

    private async Task StartCurrentAsync(CancellationToken cancellationToken = default)
    {
        var track = Queue.Current;
        if (track is null) return;
        await _audioEngine.PlayAsync(track, cancellationToken);
        _sessionTrack = track;
        _sessionStartedAtUtc = DateTimeOffset.UtcNow;
        _sessionListened = TimeSpan.Zero;
        _listeningClock.Restart();
        CurrentTrackChanged?.Invoke(track);
    }

    private async Task FinishListeningSessionAsync(bool completed, CancellationToken cancellationToken)
    {
        _listeningClock.Stop();
        var track = _sessionTrack;
        var listened = _sessionListened + _listeningClock.Elapsed;
        _sessionTrack = null;
        _sessionListened = TimeSpan.Zero;
        _listeningClock.Reset();
        if (track is null || listened < TimeSpan.FromSeconds(1)) return;

        try
        {
            await _userMusicData.RecordPlayAsync(track, _sessionStartedAtUtc, listened, completed, cancellationToken);
            ListeningHistoryChanged?.Invoke();
        }
        catch (Exception exception) { _logger.LogWarning(exception, "Could not record listening history for {TrackId}.", track.Id); }
    }

    private void OnDurationChanged(TimeSpan duration) => PlaybackDurationChanged?.Invoke();

    private void OnPositionChanged(TimeSpan position)
    {
        if (_disposed) return;

        // Keep the UI seek bar responsive without persisting every audio-engine tick.
        var now = Stopwatch.GetTimestamp();
        var previousUi = Interlocked.Read(ref _lastUiPositionTimestamp);
        if ((previousUi == 0 || Stopwatch.GetElapsedTime(previousUi, now) >= TimeSpan.FromMilliseconds(200)) &&
            Interlocked.CompareExchange(ref _lastUiPositionTimestamp, now, previousUi) == previousUi)
            PlaybackPositionChanged?.Invoke();

        if (_sessionTrack is null || !_listeningClock.IsRunning) return;
        var previousSave = Interlocked.Read(ref _lastPeriodicSaveTimestamp);
        if (previousSave != 0 && Stopwatch.GetElapsedTime(previousSave, now) < TimeSpan.FromSeconds(10)) return;
        if (Interlocked.CompareExchange(ref _lastPeriodicSaveTimestamp, now, previousSave) == previousSave)
            _ = SaveStateAsync();
    }

    private void OnEndReached(object? sender, EventArgs args)
    {
        if (_disposed) return;
        var generation = Interlocked.Read(ref _playbackGeneration);
        _ = Task.Run(() => AdvanceAfterEndAsync(generation));
    }

    private async Task AdvanceAfterEndAsync(long generation)
    {
        try
        {
            await _transitionGate.WaitAsync();
            try
            {
                if (_disposed || generation != Interlocked.Read(ref _playbackGeneration)) return;
                await FinishListeningSessionAsync(true, CancellationToken.None);
                if (Queue.AdvanceOnEnd() is not null) await StartCurrentAsync();
                else CurrentTrackChanged?.Invoke(null);
                QueueChanged?.Invoke();
                await SaveStateCoreAsync(CancellationToken.None);
            }
            finally { _transitionGate.Release(); }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to advance the playback queue.");
            PlaybackError?.Invoke(exception.Message);
        }
    }

    private void OnPlaybackError(string message) => PlaybackError?.Invoke(message);
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        await SaveStateAsync();
        await FinishListeningSessionAsync(false, CancellationToken.None);
        _disposed = true;
        _audioEngine.EndReached -= OnEndReached;
        _audioEngine.PlaybackError -= OnPlaybackError;
        _audioEngine.PositionChanged -= OnPositionChanged;
        _audioEngine.DurationChanged -= OnDurationChanged;
        _audioEngine.AudioOutputRecovered -= OnAudioOutputRecovered;
    }
}
