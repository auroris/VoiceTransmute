using System.Runtime.InteropServices;
using SileroVad;

namespace VoiceTransmute;

internal sealed class SpeechGate : IDisposable
{
    public const int SampleRate = 16000;
    private const int MaxPhraseSeconds = 30;
    private readonly Vad vad = new();
    private readonly VadStream detector;
    // Keep enough original PCM to recover any segment the streaming detector can return.
    private readonly short[] history = new short[(MaxPhraseSeconds + 2) * SampleRate];
    private int position;
    private int previousEnd;

    public SpeechGate()
    {
        detector = vad.CreateStream(new VadOptions
        {
            SampleRate = SampleRate, Threshold = 0.65f, MinSpeechDurationMs = 300,
            MinSilenceDurationMs = 300, SpeechPadMs = 300, MaxSpeechDurationSeconds = MaxPhraseSeconds
        });
    }

    public void Push(ReadOnlySpan<byte> pcm, Action<byte[]> onPhrase)
    {
        var samples = MemoryMarshal.Cast<byte, short>(pcm);
        var normalized = new float[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            history[position] = samples[i];
            position = (position + 1) % history.Length;
            normalized[i] = samples[i] / 32768f;
        }
        foreach (var segment in detector.Push(normalized)) Emit(segment);
        // Silero exposes 32-bit sample positions. Rebase long-running sessions before they overflow.
        if (detector.SamplesProcessed >= 12L * 3600 * SampleRate)
        {
            foreach (var segment in detector.Flush()) Emit(segment);
            Reset();
        }

        void Emit(VadSpeech segment)
        {
            int firstSample = Math.Max(previousEnd, segment.Start);
            int length = segment.End - firstSample;
            if (length <= 0) return;
            previousEnd = segment.End;
            int start = firstSample % history.Length;
            int first = Math.Min(length, history.Length - start);
            var result = new byte[length * sizeof(short)];
            Buffer.BlockCopy(history, start * sizeof(short), result, 0, first * sizeof(short));
            Buffer.BlockCopy(history, 0, result, first * sizeof(short), result.Length - first * sizeof(short));
            onPhrase(result);
        }
    }

    public void Reset()
    {
        detector.Reset();
        position = 0;
        previousEnd = 0;
    }

    public void Dispose() { detector.Dispose(); vad.Dispose(); }
}
