using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace VoiceTransmute;

internal sealed class ElevenLabs(HttpClient http, string model, bool removeNoise, string directory, Action? generated = null)
{
    public static void SetApiKey(HttpClient client, string? key)
    {
        client.DefaultRequestHeaders.Remove("xi-api-key");
        if (key != null) client.DefaultRequestHeaders.Add("xi-api-key", key);
    }

    public static async Task<(long Remaining, long Total)> CreditsAsync(HttpClient http, CancellationToken cancellation)
    {
        var plan = await http.GetFromJsonAsync<JsonElement>("v1/user/subscription", cancellation);
        if (!plan.TryGetProperty("character_count", out var count) || !count.TryGetInt64(out long used) || used < 0 ||
            !plan.TryGetProperty("character_limit", out var limit) || !limit.TryGetInt64(out long total) || total < 0)
            throw new InvalidDataException("ElevenLabs did not return a valid credit balance.");
        return (Math.Max(0, total - used), total);
    }

    private static Choice ReadVoice(JsonElement item)
    {
        var id = item.GetProperty("voice_id").GetString()!;
        var name = item.TryGetProperty("name", out var value) ? value.GetString() : null;
        return new Choice(id, string.IsNullOrWhiteSpace(name) ? id : name);
    }

    public static async Task<Choice> VoiceAsync(HttpClient http, string id, CancellationToken cancellation)
    {
        var item = await http.GetFromJsonAsync<JsonElement>($"v1/voices/{Uri.EscapeDataString(id)}", cancellation);
        return ReadVoice(item);
    }

    public static async Task<List<Choice>> VoicesAsync(HttpClient http, CancellationToken cancellation)
    {
        var voices = new List<Choice>();
        string? next = null;
        do
        {
            var path = "v2/voices?page_size=100" + (next == null ? "" : "&next_page_token=" + Uri.EscapeDataString(next));
            var page = await http.GetFromJsonAsync<JsonElement>(path, cancellation);
            foreach (var item in page.GetProperty("voices").EnumerateArray())
                voices.Add(ReadVoice(item));
            next = page.TryGetProperty("has_more", out var more) && more.GetBoolean()
                ? page.GetProperty("next_page_token").GetString() : null;
        } while (!string.IsNullOrEmpty(next));
        return voices;
    }

    public static async Task<(List<Choice> Conversion, List<Choice> Tts)> ModelsAsync(HttpClient http, CancellationToken cancellation)
    {
        var conversion = new List<Choice>();
        var tts = new List<Choice>();
        var models = await http.GetFromJsonAsync<JsonElement>("v1/models", cancellation);
        foreach (var item in models.EnumerateArray())
        {
            var choice = new Choice(item.GetProperty("model_id").GetString()!, item.GetProperty("name").GetString()!);
            if (item.GetProperty("can_do_voice_conversion").GetBoolean()) conversion.Add(choice);
            if (item.GetProperty("can_do_text_to_speech").GetBoolean()) tts.Add(choice);
        }
        return (conversion, tts);
    }

    public async Task<string> SpeakAsync(string text, string voice, string ttsModel, TtsSettings? settings, CancellationToken cancellation)
    {
        var files = new Recordings(directory);
        using var source = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
        await files.SaveAsync("-sent.txt", source, cancellation);
        var path = $"v1/text-to-speech/{Uri.EscapeDataString(voice)}?output_format=mp3_44100_128";
        var body = new Dictionary<string, object> { ["text"] = text, ["model_id"] = ttsModel };
        if (settings != null)
        {
            var overrides = new Dictionary<string, double> { ["stability"] = settings.Stability / 100d };
            if (settings.Similarity is int similarity) overrides["similarity_boost"] = similarity / 100d;
            body["voice_settings"] = overrides;
        }
        using var response = await http.PostAsJsonAsync(path, body, cancellation);
        return await SaveAudioAsync(response, files, cancellation);
    }

    public async Task<string> ConvertAsync(Stream audio, string filename, string voice,
        CancellationToken cancellation)
    {
        if (audio.Length == 0)
            throw new InvalidDataException("The input recording is empty.");

        var files = new Recordings(directory);
        var sent = await files.SaveAsync("-sent" + Path.GetExtension(filename), audio, cancellation);
        using var form = new MultipartFormDataContent();
        var file = new StreamContent(File.OpenRead(sent));
        var mediaType = Path.GetExtension(filename).ToLowerInvariant() switch
        {
            ".webm" => "audio/webm",
            ".wav" => "audio/wav",
            ".mp3" => "audio/mpeg",
            _ => "application/octet-stream"
        };
        file.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        form.Add(file, "audio", filename);
        form.Add(new StringContent(model), "model_id");
        form.Add(new StringContent(removeNoise ? "true" : "false"), "remove_background_noise");
        var path = $"v1/voice-changer/{Uri.EscapeDataString(voice)}?output_format=mp3_44100_128";
        using var response = await http.PostAsync(path, form, cancellation);
        return await SaveAudioAsync(response, files, cancellation);
    }

    private async Task<string> SaveAudioAsync(HttpResponseMessage response, Recordings files,
        CancellationToken cancellation)
    {
        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellation);
            throw new HttpRequestException($"ElevenLabs returned {(int)response.StatusCode}: {detail}");
        }

        generated?.Invoke();
        using var audio = await response.Content.ReadAsStreamAsync(cancellation);
        return await files.SaveAsync("-received.mp3", audio, cancellation);
    }
}
