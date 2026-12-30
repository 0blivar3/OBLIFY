using DiscordRPC;
using Microsoft.Extensions.Logging;
using OBLIFY.Core.Models;

namespace OBLIFY.App.Services;

/// <summary>Optional Discord Rich Presence integration. Missing Discord or configuration never blocks playback.</summary>
public sealed class DiscordPresenceService : IDisposable
{
    private readonly ILogger<DiscordPresenceService> _logger;
    private readonly DiscordRpcClient? _client;
    private readonly object _sync = new();
    private bool _disposed;

    public string Status { get; }

    public DiscordPresenceService(ILogger<DiscordPresenceService> logger)
    {
        _logger = logger;
        var applicationId = Environment.GetEnvironmentVariable("OBLIFY_DISCORD_CLIENT_ID");
        if (string.IsNullOrWhiteSpace(applicationId) || !ulong.TryParse(applicationId, out _))
        {
            Status = "Not configured · set OBLIFY_DISCORD_CLIENT_ID to enable Discord Rich Presence.";
            return;
        }

        try
        {
            _client = new DiscordRpcClient(applicationId);
            if (_client.Initialize())
                Status = "Discord Rich Presence is connected.";
            else
                Status = "Discord is not running · Rich Presence will reconnect when available.";
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Discord Rich Presence could not initialize.");
            Status = "Discord Rich Presence is unavailable; playback is unaffected.";
        }
    }

    public void Update(Track? track, bool isPlaying)
    {
        lock (_sync)
        {
            if (_disposed || _client is null) return;
            try
            {
                if (track is null)
                {
                    _client.ClearPresence();
                    return;
                }

                var artist = string.IsNullOrWhiteSpace(track.Artist) ? "Unknown Artist" : track.Artist;
                var album = string.IsNullOrWhiteSpace(track.Album) ? "Unknown Album" : track.Album;
                _client.SetPresence(new RichPresence
                {
                    Details = Limit(track.Title, 128),
                    State = Limit($"{artist} · {album}" + (isPlaying ? string.Empty : " · Paused"), 128),
                    Type = ActivityType.Listening
                });
            }
            catch (Exception exception)
            {
                _logger.LogDebug(exception, "Could not update Discord Rich Presence.");
            }
        }
    }

    private static string Limit(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..(maxLength - 1)] + "…";

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            try { _client?.Dispose(); }
            catch (Exception exception) { _logger.LogDebug(exception, "Could not clean up Discord Rich Presence."); }
        }
    }
}
