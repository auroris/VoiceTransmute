using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VoiceTransmute;

internal sealed record Choice(string Id, string Name)
{
    public override string ToString() => Name;
}

internal enum StabilityPreset { Creative = 0, Natural = 50, Robust = 100 }

internal sealed record TtsSettings(int Stability, int? Similarity)
{
    public static bool UsesPresets(string modelId) => modelId is "eleven_v3" or "eleven_v3_conversational";
}

internal sealed class Settings
{
    private const string ApiKeyPreference = "api_key";
    private readonly string directory;
    public Dictionary<string, string> Preferences { get; private set; }
    public string? ApiKey { get; private set; }
    public bool HasSavedKey => !string.IsNullOrEmpty(Preferences.GetValueOrDefault(ApiKeyPreference));
    public string RecordingDirectory => Preferences.GetValueOrDefault("recordings_dir") ?? directory;
    public bool RemoveNoise => bool.TryParse(Preferences.GetValueOrDefault("remove_noise"), out bool enabled) && enabled;

    public Settings()
    {
        directory = FindDirectory();
        Preferences = LoadPreferences();
        if (!HasSavedKey) return;
        try
        {
            var bytes = Convert.FromBase64String(Preferences[ApiKeyPreference]);
            ApiKey = Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            // Keep the original value until the user explicitly replaces or removes it.
            ApiKey = null;
        }
    }

    private static string FindDirectory()
    {
        if (File.Exists("VoiceTransmute.csproj")) return Directory.GetCurrentDirectory();
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "preferences.json")))
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "VoiceTransmute.csproj"))) return dir.FullName;
        return AppContext.BaseDirectory;
    }

    public void SaveApiKey(string? key)
    {
        var updated = new Dictionary<string, string>(Preferences);
        if (key == null) updated.Remove(ApiKeyPreference);
        else updated[ApiKeyPreference] = Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));

        SavePreferences(updated);
        Preferences = updated;
        ApiKey = key;
    }

    public TtsSettings? GetTtsSettings(string voiceId, string modelId)
    {
        string prefix = $"tts:{voiceId}:{modelId}:";
        if (!int.TryParse(Preferences.GetValueOrDefault(prefix + "stability"), out int stability)
            || stability is < 0 or > 100) return null;
        if (TtsSettings.UsesPresets(modelId))
            return Enum.IsDefined((StabilityPreset)stability) ? new(stability, null) : null;
        return int.TryParse(Preferences.GetValueOrDefault(prefix + "similarity"), out int similarity)
            && similarity is >= 0 and <= 100 ? new(stability, similarity) : null;
    }

    public void SaveTtsSettings(string voiceId, string modelId, TtsSettings? values)
    {
        var updated = new Dictionary<string, string>(Preferences);
        string prefix = $"tts:{voiceId}:{modelId}:";
        Set("stability", values?.Stability);
        Set("similarity", values?.Similarity);
        SavePreferences(updated);
        Preferences = updated;

        void Set(string field, int? value)
        {
            if (value.HasValue) updated[prefix + field] = value.Value.ToString();
            else updated.Remove(prefix + field);
        }
    }

    private Dictionary<string, string> LoadPreferences()
    {
        string path = Path.Combine(directory, "preferences.json");
        if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public void SavePreferences() => SavePreferences(Preferences);

    private void SavePreferences(Dictionary<string, string> preferences)
    {
        var temp = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(preferences, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, Path.Combine(directory, "preferences.json"), true);
        }
        finally { File.Delete(temp); }
    }
}
