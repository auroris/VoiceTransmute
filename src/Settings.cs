using System.Text.Json;

namespace VoiceTransmute;

internal sealed record Choice(string Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed class Settings
{
    private readonly Dictionary<string, string> values = new();
    private readonly string directory;

    public Settings()
    {
        directory = Directory.GetCurrentDirectory();
        if (!File.Exists(".env") && !File.Exists(".env.local") && !File.Exists("VoiceTransmute.csproj"))
        {
            directory = AppContext.BaseDirectory;
            if (!File.Exists(Path.Combine(directory, ".env.local")) && !File.Exists(Path.Combine(directory, ".env")))
                for (var dir = new DirectoryInfo(directory); dir != null; dir = dir.Parent)
                    if (File.Exists(Path.Combine(dir.FullName, "VoiceTransmute.csproj"))) { directory = dir.FullName; break; }
        }
        foreach (var path in new[] { ".env", ".env.local" }.Select(name => Path.Combine(directory, name)).Where(File.Exists))
        {
            foreach (var line in File.ReadLines(path))
            {
                var pair = line.Trim().Split('=', 2, StringSplitOptions.TrimEntries);
                if (pair.Length == 2 && !pair[0].StartsWith('#'))
                    values[pair[0]] = pair[1].Trim('"', '\'');
            }
        }
    }

    public string? Get(string key)
    {
        var value = Environment.GetEnvironmentVariable(key) ?? values.GetValueOrDefault(key);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public bool Enabled(string key) => Get(key)?.ToLowerInvariant() is "true" or "1" or "yes";

    public string RecordingDirectory => Path.GetFullPath(Get("RECORDINGS_DIR") ?? ".", directory);

    public Dictionary<string, string> LoadPreferences()
    {
        string path = Path.Combine(directory, "preferences.json");
        if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public void SavePreferences(Dictionary<string, string> preferences)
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
