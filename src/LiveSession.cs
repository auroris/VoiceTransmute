using System.Threading.Channels;
using NAudio.Wave;

namespace VoiceTransmute;

internal sealed class LiveSession(ElevenLabs api, Settings settings, string voiceId, string ttsModel, AudioDevice? input, AudioDevice output, bool pushToTalk, bool playbackPtt,
    Action<string> report)
{
    private sealed record Request(string Voice, byte[]? Recording = null, string? Text = null, TtsSettings? Tuning = null);
    private readonly Channel<Request> requests = Channel.CreateBounded<Request>(8);
    private readonly object captureLock = new();
    private SpeechGate? gate;
    private string voice = voiceId;
    private bool muted;
    private MemoryStream? heldAudio;
    private string heldVoice = voiceId;
    private bool skipFirstBuffer;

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

    public bool Speak(string text)
    {
        var id = Volatile.Read(ref voice);
        return requests.Writer.TryWrite(new Request(id, Text: text, Tuning: settings.GetTtsSettings(id, ttsModel)));
    }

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
        using var detector = input != null && !pushToTalk ? new SpeechGate() : null;
        var mic = input == null ? null : new AudioConnection(input, true, report);
        var speakers = new AudioConnection(output, false, report);
        using var notifications = new AudioNotifications(mic, speakers);
        notifications.Start();
        lock (captureLock) gate = detector;
        var clips = new SessionPlayback(playback.Reader, playbackPtt);
        var play = speakers.RunAsync(index => clips.PlayAsync(index, speakers, token), token);
        var record = mic == null ? Task.Delay(Timeout.Infinite, token)
            : mic.RunAsync(index => RecordAsync(index, mic, token), token);
        var generate = GenerateAsync();
        try
        {
            var ended = await Task.WhenAny(record, generate, play);
            await ended;
        }
        finally
        {
            await session.CancelAsync();
            requests.Writer.TryComplete();
            await Task.WhenAll(record, generate, play).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            lock (captureLock)
            {
                gate = null;
                heldAudio?.Dispose();
                heldAudio = null;
            }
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
                        result = await api.SpeakAsync(request.Text!, request.Voice, ttsModel, request.Tuning, CancellationToken.None);
                    }
                    report($"Saved {Path.GetFileName(result)}");
                    await playback.Writer.WriteAsync(result, token);
                }
                catch (Exception e) when (!token.IsCancellationRequested) { report($"Speech request failed: {e.Message}"); }
            }
        }
    }

    private async Task RecordAsync(int index, AudioConnection mic, CancellationToken token)
    {
        using var capture = new WaveInEvent
        {
            DeviceNumber = index, WaveFormat = new WaveFormat(SpeechGate.SampleRate, 16, 1), BufferMilliseconds = 32
        };
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var changed = mic.Changed;
        int buffers = 0;
        capture.RecordingStopped += (_, _) => stopped.TrySetResult();
        capture.DataAvailable += (_, e) =>
        {
            if (token.IsCancellationRequested || changed.IsCompleted) return;
            Capture(e.Buffer.AsSpan(0, e.BytesRecorded));
            if (Interlocked.Increment(ref buffers) == 1) mic.Working();
        };
        capture.StartRecording();
        mic.Opened();
        try
        {
            // WinMM can stop delivering buffers without raising RecordingStopped.
            int previous = 0;
            while (!stopped.Task.IsCompleted && !changed.IsCompleted)
            {
                await Task.WhenAny(stopped.Task, changed, Task.Delay(1000, token));
                token.ThrowIfCancellationRequested();
                int current = Volatile.Read(ref buffers);
                if (current == previous) return;
                previous = current;
            }
        }
        finally
        {
            try
            {
                capture.StopRecording();
                await Task.WhenAny(stopped.Task, Task.Delay(250));
            }
            finally
            {
                lock (captureLock)
                {
                    gate?.Reset();
                    heldAudio?.SetLength(0);
                    skipFirstBuffer = true;
                }
            }
        }
    }
}
