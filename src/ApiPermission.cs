using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using NAudio.Wave;

namespace VoiceTransmute;

internal enum Access { Granted, Denied, InvalidKey, Unverified }

internal sealed record ApiPermission(string Name, string Purpose, string Path, Func<HttpContent>? Probe = null)
{
    // ElevenLabs doesn't expose a personal key's scopes. Check each operation separately.
    // Use a nonexistent voice with no speech content so neither POST can generate audio.
    private const string ProbeVoice = "00000000000000000000";
    public static readonly ApiPermission[] Required =
    [
        new("Voice Changer → Access", "Mic and file conversion", $"v1/voice-changer/{ProbeVoice}", EmptyRecording),
        new("Text to Speech → Access", "Typed speech", $"v1/text-to-speech/{ProbeVoice}", () => JsonContent.Create(new { text = "" })),
        new("Voices → Read", "Voice list and names", "v2/voices?page_size=1"),
        new("Models → Read", "Model lists", "v1/models"),
        new("User → Read", "Credit balance", "v1/user/subscription")
    ];

    private static HttpContent EmptyRecording()
    {
        // A zero-byte upload is rejected before authentication. Send a WAV header with zero samples.
        using var stream = new MemoryStream();
        using (new WaveFileWriter(stream, new WaveFormat(SpeechGate.SampleRate, 16, 1))) { }
        var audio = new ByteArrayContent(stream.ToArray());
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        return new MultipartFormDataContent
        {
            { audio, "audio", "empty.wav" },
            { new StringContent(Program.DefaultModel), "model_id" }
        };
    }

    public async Task<Access> CheckAsync(HttpClient http, string key, CancellationToken token)
    {
        using var request = new HttpRequestMessage(Probe == null ? HttpMethod.Get : HttpMethod.Post, Path)
            { Content = Probe?.Invoke() };
        // A candidate overrides the saved header only on this request.
        request.Headers.Add("xi-api-key", key);
        try
        {
            using var response = await http.SendAsync(request, token);
            if (response.IsSuccessStatusCode) return Access.Granted;
            bool denied = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
            if (!denied && response.StatusCode is not (HttpStatusCode.BadRequest or HttpStatusCode.NotFound))
                return Access.Unverified;

            var (code, status) = await ReadErrorAsync(response.Content, token);
            if (code == "invalid_api_key" || status == "invalid_api_key") return Access.InvalidKey;
            if (denied || code == "insufficient_permissions" || status == "missing_permissions") return Access.Denied;

            // Only recognize specific post-authentication failures, never a generic 400/404/422.
            if (Probe != null && (ExpectedError(code) || ExpectedError(status))) return Access.Granted;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
        return Access.Unverified;
    }

    private static bool ExpectedError(string? value) =>
        value is "voice_not_found" or "empty_text" or "text_too_short" or "audio_too_short" or "invalid_audio";

    private static async Task<(string? Code, string? Status)> ReadErrorAsync(HttpContent content, CancellationToken token)
    {
        try
        {
            using var document = JsonDocument.Parse(await content.ReadAsByteArrayAsync(token));
            var error = document.RootElement;
            if (error.ValueKind != JsonValueKind.Object || !error.TryGetProperty("detail", out var detail) ||
                detail.ValueKind != JsonValueKind.Object) return default;
            string? Field(string name) => detail.TryGetProperty(name, out var value) ? value.ToString() : null;
            return (Field("code"), Field("status"));
        }
        catch (JsonException) { return default; }
    }
}
