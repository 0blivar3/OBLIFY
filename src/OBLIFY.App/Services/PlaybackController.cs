using Microsoft.Extensions.Logging;
using OBLIFY.Core.Enums;
using OBLIFY.Core.Interfaces;
using OBLIFY.Core.Models;
using OBLIFY.Core.Playback;

namespace OBLIFY.App.Services;

/// <summary>Coordinates the domain queue with the audio engine and advances automatically at track end.</summary>
public sealed class PlaybackController : IAsyncDisposable, IDisposable
{
    private readonly IAudioEngine _audioEngine;
    private readonly ILogger<PlaybackController> _logger;
    private readonly SemaphoreSlim _transitionGate = new(1, 1);
    private long _playbackGeneration;
    private bool _disposed;

    public PlaybackQueue Queue { get; }

    public event Action<Track?>? CurrentTrackChanged;
    public event Action? QueueChanged;
    public event Action<string>? PlaybackError;

    public PlaybackController(
        IAudioEngine audioEngine,
        PlaybackQueue queue,
        ILogger<PlaybackController> logger)
    {
        _audioEngine = audioEngine;
        Queue = queue;
        _logger = logger;
        _audioEngine.EndReached += OnEndReached;
        _audioEngine.PlaybackError += OnPlaybackError;
    }

    public Task PlayAsync(Track track, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        return PlayQueueAsync([track], cancellationToken: cancellationToken);
    }

    public async Task PlayQueueAsync(
        IEnumerable<Track> tracks,
        int startIndex = 0,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(tracks);
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            Interlocked.Increment(ref _playbackGeneration);
            Queue.Replace(tracks, startIndex);
            QueueChanged?.Invoke();
            await StartCurrentAsync(cancellationToken);
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public Task PauseAsync(CancellationToken cancellationToken = default) =>
        _audioEngine.PauseAsync(cancellationToken);

    public Task ResumeAsync(CancellationToken cancellationToken = default) =>
        _audioEngine.ResumeAsync(cancellationToken);

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            Interlocked.Increment(ref _playbackGeneration);
            await _audioEngine.StopAsync(cancellationToken);
            CurrentTrackChanged?.Invoke(null);
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default) =>
        _audioEngine.SeekAsync(position, cancellationToken);

    public Task SetVolumeAsync(float volume, CancellationToken cancellationToken = default) =>
        _audioEngine.SetVolumeAsync(volume, cancellationToken);

    public async Task NextAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            Interlocked.Increment(ref _playbackGeneration);
            if (Queue.Next() is not null)
                await StartCurrentAsync(cancellationToken);
            QueueChanged?.Invoke();
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public async Task PreviousAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            Interlocked.Increment(ref _playbackGeneration);
            if (Queue.Previous() is not null)
                await StartCurrentAsync(cancellationToken);
            QueueChanged?.Invoke();
        }
        finally
        {
            _transitionGate.Release();
        }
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
            if (Queue.RemoveAt(index) is null) return;
            QueueChanged?.Invoke();
            if (wasCurrent)
            {
                Interlocked.Increment(ref _playbackGeneration);
                if (Queue.Current is not null)
                    await StartCurrentAsync(cancellationToken);
                else
                {
                    await _audioEngine.StopAsync(cancellationToken);
                    CurrentTrackChanged?.Invoke(null);
                }
            }
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public bool MoveQueueItem(int oldIndex, int newIndex)
    {
        ThrowIfDisposed();
        var moved = Queue.Move(oldIndex, newIndex);
        if (moved) QueueChanged?.Invoke();
        return moved;
    }

    public async Task ClearQueueAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _transitionGate.WaitAsync(cancellationToken);
        try
        {
            Interlocked.Increment(ref _playbackGeneration);
            Queue.Clear();
            await _audioEngine.StopAsync(cancellationToken);
            CurrentTrackChanged?.Invoke(null);
            QueueChanged?.Invoke();
        }
        finally
        {
            _transitionGate.Release();
        }
    }

    public void SetShuffle(bool enabled) => Queue.ShuffleEnabled = enabled;

    public void SetRepeatMode(PlaybackRepeatMode mode) => Queue.RepeatMode = mode;

    private async Task StartCurrentAsync(CancellationToken cancellationToken = default)
    {
        var track = Queue.Current;
        if (track is null)
            return;

        await _audioEngine.PlayAsync(track, cancellationToken);
        CurrentTrackChanged?.Invoke(track);
    }

    private void OnEndReached(object? sender, EventArgs args)
    {
        if (_disposed)
            return;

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
                if (_disposed || generation != Interlocked.Read(ref _playbackGeneration))
                    return;

                if (Queue.AdvanceOnEnd() is not null)
                    await StartCurrentAsync();
                else
                    CurrentTrackChanged?.Invoke(null);
                QueueChanged?.Invoke();
            }
            finally
            {
                _transitionGate.Release();
            }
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

    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return ValueTask.CompletedTask;

        _disposed = true;
        _audioEngine.EndReached -= OnEndReached;
        _audioEngine.PlaybackError -= OnPlaybackError;
        return ValueTask.CompletedTask;
    }
}
