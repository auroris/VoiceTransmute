namespace VoiceTransmute;

internal static class Program
{
    internal static readonly Choice DefaultVoice = new("S9AUzrVuj5nElOcWrzo1", "Aleena");
    internal const string DefaultModel = "eleven_multilingual_sts_v2";
    internal const string DefaultTtsModel = "eleven_multilingual_v2";
    private const string Usage = """
        dotnet run
        dotnet run -- convert <recording> <output.mp3> [--voice ID] [--model ID]
        dotnet run -- devices
        Desktop overrides: --input INDEX|off --output INDEX --voice ID --model ID --hotkey Shift+Enter|Mouse5|off
        """;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--help"] or ["-h"]) { Console.WriteLine(Usage); return 0; }
        try
        {
            if (args is ["devices"])
            {
                foreach (bool input in new[] { true, false })
                    foreach (var device in LiveSession.Devices(input))
                        Console.WriteLine($"{(input ? "Input" : "Output")} {device.Id}: {device.Name}");
                return 0;
            }

            bool file = args.FirstOrDefault() == "convert";
            if (file && args.Length < 3) throw new ArgumentException(Usage);
            var options = new Dictionary<string, string>();
            for (int i = file ? 3 : 0; i < args.Length; i += 2)
            {
                var key = args[i];
                bool valid = key is "--voice" or "--model" || (!file && key is ("--input" or "--output" or "--hotkey"));
                if (!valid || i + 1 >= args.Length || args[i + 1].StartsWith("--") ||
                    string.IsNullOrWhiteSpace(args[i + 1]) || !options.TryAdd(key, args[i + 1]))
                    throw new ArgumentException(Usage);
            }

            var settings = new Settings();
            using var http = new HttpClient { BaseAddress = new Uri("https://api.elevenlabs.io/"), Timeout = TimeSpan.FromMinutes(5) };
            var keyValue = settings.Get("ELEVENLABS_API_KEY");
            if (keyValue != null) http.DefaultRequestHeaders.Add("xi-api-key", keyValue);
            if (file)
            {
                if (keyValue == null) throw new ArgumentException("Set ELEVENLABS_API_KEY in .env.local or the environment.");
                var voice = options.GetValueOrDefault("--voice") ?? settings.Get("ELEVENLABS_VOICE_ID") ?? DefaultVoice.Id;
                var model = options.GetValueOrDefault("--model") ?? settings.Get("ELEVENLABS_MODEL_ID") ?? DefaultModel;
                var dir = settings.LoadPreferences().GetValueOrDefault("recordings_dir") ?? settings.RecordingDirectory;
                var api = new ElevenLabs(http, model, settings.Enabled("REMOVE_BACKGROUND_NOISE"), dir);
                using var stop = new CancellationTokenSource();
                Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
                ConvertFileAsync(api, args[1], args[2], voice, stop.Token).GetAwaiter().GetResult();
            }
            else
            {
                ApplicationConfiguration.Initialize();
                using var window = new MainWindow(http, settings, options);
                Application.Run(window);
            }
            return 0;
        }
        catch (OperationCanceledException) { return 1; }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    internal static async Task ConvertFileAsync(ElevenLabs api, string source, string destination, string voice, CancellationToken token)
    {
        destination = Path.GetFullPath(destination);
        if (!Path.GetExtension(destination).Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFullPath(source).Equals(destination, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a separate .mp3 file for the output.");

        using var input = File.OpenRead(source);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                var received = await api.ConvertAsync(input, Path.GetFileName(source), voice, token);
                using var mp3 = File.OpenRead(received);
                await mp3.CopyToAsync(output, token);
            }
            File.Move(temporary, destination, true);
        }
        finally { File.Delete(temporary); }
        Console.WriteLine($"Saved {destination}");
    }
}
