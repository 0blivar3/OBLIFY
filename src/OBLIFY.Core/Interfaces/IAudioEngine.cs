using OBLIFY.Core.Models;
namespace OBLIFY.Core.Interfaces;

public interface IAudioEngine : IAsyncDisposable
{
    event Action<TimeSpan>? PositionChanged;
    event Action<TimeSpan>? DurationChanged;
    event Action<string>? PlaybackError;
    event EventHandler? EndReached;
    event Action<string>? AudioOutputRecovered;
    string? SelectedAudioOutputDeviceId { get; }
    IReadOnlyList<AudioOutputDeviceInfo> GetAudioOutputDevices();
    Task<bool> SetAudioOutputDeviceAsync(string? deviceId, CancellationToken cancellationToken = default);
    bool IsPlaying { get; }
    TimeSpan Position { get; }
    TimeSpan Duration { get; }
    float Volume { get; }
    Task PlayAsync(Track track, CancellationToken cancellationToken = default);
    Task PauseAsync(CancellationToken cancellationToken = default);
    Task ResumeAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default);
    Task SetVolumeAsync(float volume, CancellationToken cancellationToken = default);
}
