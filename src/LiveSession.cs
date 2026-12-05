using System.Runtime.InteropServices;
using System.Threading.Channels;
using NAudio;
using NAudio.Wave;

namespace VoiceTransmute;

internal sealed class LiveSession(ElevenLabs api, string voiceId, string ttsModel, int? input, int output, bool pushToTalk, bool playbackPtt,
    Action<string> report)
{
    private sealed record Request(string Voice, byte[]? Recording = null, string? Text = null);
    private readonly Channel<Request> requests = Channel.CreateBounded<Request>(8);
    private readonly object captureLock = new();
    private SpeechGate? gate;
    private string voice = voiceId;
    private bool muted;
    private MemoryStream? heldAudio;
    private string heldVoice = voiceId;
    private bool skipFirstBuffer;

    public static List<Choice> Devices(bool input)
    {
        var devices = new List<Choice>();
        int count = input ? WaveInEvent.DeviceCount : WaveInterop.waveOutGetNumDevs();
        if (count > 0) devices.Add(new("-1", "Windows default"));
        for (int i = 0; i < count; i++)
        {
            string name;
            if (input) name = WaveInEvent.GetCapabilities(i).ProductName;
            else
            {
                MmException.Try(WaveInterop.waveOutGetDevCaps(i, out var caps, Marshal.SizeOf<WaveOutCapabilities>()), "waveOutGetDevCaps");
                name = caps.ProductName;
            }
            devices.Add(new(i.ToString(), name));
        }
        if (input) devices.Add(new("off", "Off (typed speech only)"));
        return devices;
    }

    public void SetVoice(string id) => Volatile.Write(ref voice, id);

    public bool ToggleMute()
    {
        lock (captureLock)
        {
            muted = !muted;
            gate?.Reset();
            return muted;
        }
    }

    public bool Speak(string text) => requests.Writer.TryWrite(new Request(Volatile.Read(ref voice), Text: text));

    public void SetTalking(bool pressed)
    {
        lock (captureLock)
        {
            if (pressed && heldAudio == null)
            {
                heldAudio = new MemoryStream();
                heldVoice = Volatile.Read(ref voice);
                skipFirstBuffer = true; // The current driver buffer can contain samples from before the press.
            }
            else if (!pressed && heldAudio != null)
            {
                if (heldAudio.Length > 0) QueuePhrase(heldAudio.ToArray(), heldVoice);
                heldAudio.Dispose();
                heldAudio = null;
            }
        }
    }

    private void QueuePhrase(byte[] pcm, string id)
    {
        if (!requests.Writer.TryWrite(new Request(id, Recording: pcm)))
            report("Speech queue is full. Skipped microphone phrase.");
    }

    internal void Capture(ReadOnlySpan<byte> buffer)
    {
        lock (captureLock)
        {
            if (muted) return;
            if (!pushToTalk)
            {
                gate?.Push(buffer, pcm => QueuePhrase(pcm, Volatile.Read(ref voice)));
            }
            else if (heldAudio != null)
            {
                if (!skipFirstBuffer) heldAudio.Write(buffer);
                skipFirstBuffer = false;
                if (heldAudio.Length >= 240 * SpeechGate.SampleRate * sizeof(short))
                {
                    QueuePhrase(heldAudio.ToArray(), heldVoice);
                    heldAudio.SetLength(0);
                }
            }
        }
    }

    public async Task RunAsync(CancellationToken cancellation)
    {
        using var session = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var token = session.Token;
        var playback = Channel.CreateBounded<string>(2);
        using var capture = input.HasValue ? new WaveInEvent
        {
            DeviceNumber = input.Value, WaveFormat = new WaveFormat(SpeechGate.SampleRate, 16, 1), BufferMilliseconds = 32
        } : null;
        using var detector = input.HasValue && !pushToTalk ? new SpeechGate() : null;
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (capture != null)
        {
            lock (captureLock) gate = detector;
            capture.DataAvailable += (_, e) =>
            {
                if (!token.IsCancellationRequested) Capture(e.Buffer.AsSpan(0, e.BytesRecorded));
            };
            capture.RecordingStopped += (_, e) =>
            {
                if (e.Exception != null) stopped.TrySetException(e.Exception);
                else stopped.TrySetResult();
            };
            capture.StartRecording();
        }

        var generate = GenerateAsync();
        var play = PlayAsync();
        try
        {
            var ended = await Task.WhenAny(stopped.Task, generate, play);
            await ended;
        }
        finally
        {
            await session.CancelAsync();
            if (capture != null)
            {
                capture.StopRecording();
                await stopped.Task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            lock (captureLock)
            {
                gate = null;
                heldAudio?.Dispose();
                heldAudio = null;
            }
            requests.Writer.TryComplete();
            await Task.WhenAll(generate, play).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        async Task GenerateAsync()
        {
            await foreach (var request in requests.Reader.ReadAllAsync(token))
            {
                try
                {
                    string result;
                    if (request.Recording is { } pcm)
                    {
                        using var raw = new RawSourceWaveStream(new MemoryStream(pcm), new WaveFormat(SpeechGate.SampleRate, 16, 1));
                        using var recording = new MemoryStream();
                        WaveFileWriter.WriteWavFileToStream(recording, raw);
                        recording.Position = 0;
                        token.ThrowIfCancellationRequested();
                        // Finish archiving a submitted request even if the user stops the session.
                        result = await api.ConvertAsync(recording, "utterance.wav", request.Voice, CancellationToken.None);
                    }
                    else
                    {
                        token.ThrowIfCancellationRequested();
                        result = await api.SpeakAsync(request.Text!, request.Voice, ttsModel, CancellationToken.None);
                    }
                    report($"Saved {Path.GetFileName(result)}");
                    await playback.Writer.WriteAsync(result, token);
                }
                catch (Exception e) when (!token.IsCancellationRequested) { report($"Speech request failed: {e.Message}"); }
            }
        }

        async Task PlayAsync()
        {
            await foreach (var path in playback.Reader.ReadAllAsync(token))
            {
                using var file = File.OpenRead(path);
                using var stream = new Mp3FileReaderBase(file, format => new AcmMp3FrameDecompressor(format));
                await PlayClipAsync(stream, output, playbackPtt, token);
            }
        }
    }

    private static async Task PlayClipAsync(IWaveProvider stream, int output, bool playbackPtt, CancellationToken token)
    {
        using var player = new WaveOutEvent { DeviceNumber = output, DesiredLatency = 100 };
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.PlaybackStopped += (_, e) =>
        {
            if (e.Exception != null) done.TrySetException(e.Exception);
            else done.TrySetResult();
        };
        player.Init(stream);
        token.ThrowIfCancellationRequested();
        using var key = playbackPtt ? new PlaybackKey() : null;
        player.Play();
        using var registration = token.Register(player.Stop);
        await done.Task;
    }
}
