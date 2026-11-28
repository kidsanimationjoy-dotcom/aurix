using System.IO;
using System.Text.Json;

namespace Aurix.Desktop.Services;

public sealed record SpeechVoicePreferences(string VoiceName, int Rate, int Volume);

public static class SpeechVoiceSettingsStore
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AURIX", "Desktop", "speech-voice.json");

    public static SpeechVoicePreferences Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new SpeechVoicePreferences(string.Empty, 0, 100);

            var value = JsonSerializer.Deserialize<SpeechVoicePreferences>(
                File.ReadAllText(SettingsPath));

            if (value is null)
                return new SpeechVoicePreferences(string.Empty, 0, 100);

            return value with
            {
                VoiceName = (value.VoiceName ?? string.Empty).Trim(),
                Rate = Math.Clamp(value.Rate, -4, 4),
                Volume = Math.Clamp(value.Volume, 0, 100)
            };
        }
        catch
        {
            // Corrupt optional voice preferences must never prevent startup.
            return new SpeechVoicePreferences(string.Empty, 0, 100);
        }
    }

    public static void Save(SpeechVoicePreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (preferences.VoiceName.Length > 256)
            throw new ArgumentException("The selected voice name is too long.", nameof(preferences));

        var safe = preferences with
        {
            VoiceName = preferences.VoiceName.Trim(),
            Rate = Math.Clamp(preferences.Rate, -4, 4),
            Volume = Math.Clamp(preferences.Volume, 0, 100)
        };

        var directory = Path.GetDirectoryName(SettingsPath)
            ?? throw new InvalidOperationException("AURIX settings folder is unavailable.");
        Directory.CreateDirectory(directory);

        var temporary = SettingsPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(safe));
        File.Move(temporary, SettingsPath, overwrite: true);
    }
}
