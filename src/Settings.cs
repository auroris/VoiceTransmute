using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VoiceTransmute;

internal sealed record Choice(string Id, string Name)
{
    public override string ToString() => Name;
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
