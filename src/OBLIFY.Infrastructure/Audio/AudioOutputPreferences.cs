using System.Text.Json;

namespace OBLIFY.Infrastructure.Audio;

/// <summary>Audio-output preferences that are read before the LibVLC engine is created.</summary>
public sealed class AudioOutputPreferences
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OBLIFY", "audio-output.json");

    public bool UseWasapiExclusive { get; private set; } = OperatingSystem.IsWindows();

    public AudioOutputPreferences()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            using var document = JsonDocument.Parse(File.ReadAllText(SettingsPath));
            if (document.RootElement.TryGetProperty("useWasapiExclusive", out var value) &&
                value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                UseWasapiExclusive = value.GetBoolean();
        }
        catch
        {
            // Invalid preferences must never prevent audio playback from initializing.
        }

        if (!OperatingSystem.IsWindows())
            UseWasapiExclusive = false;
    }

    public void SetUseWasapiExclusive(bool enabled)
    {
        UseWasapiExclusive = OperatingSystem.IsWindows() && enabled;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            var temporaryPath = SettingsPath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(new
            {
                useWasapiExclusive = UseWasapiExclusive
            }));
            File.Move(temporaryPath, SettingsPath, overwrite: true);
        }
        catch
        {
            // The current session remains unaffected; the user can retry on next launch.
        }
    }
}
