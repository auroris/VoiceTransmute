using System.Threading.Channels;
using NAudio.Wave;

namespace VoiceTransmute;

// One open output for the session. Each clip ends normally so F13 is held only during speech.
internal sealed class SessionPlayback(ChannelReader<string> queue, bool playbackPtt) : IWaveProvider
{
    private const int Latency = 100;
    private Task<string>? pending;
    private IWaveProvider? clip;
    private long bytesRead;
    private bool finished;
    private TimeSpan resume;

    public WaveFormat WaveFormat { get; } = new(44100, 16, 2);

    public int Read(byte[] buffer, int offset, int count)
    {
        int read = clip!.Read(buffer, offset, count);
        Interlocked.Add(ref bytesRead, read);
        finished = read == 0;
        return read;
    }

    public async Task PlayAsync(int index, AudioConnection speakers, CancellationToken token)
    {
        using var player = new WaveOutEvent { DeviceNumber = index, DesiredLatency = Latency };
        player.Init(this);
        speakers.Opened();
        while (!speakers.Changed.IsCompleted)
        {
            token.ThrowIfCancellationRequested();
            // Keep a pending read across reconnects so a stale reader cannot swallow the next clip.
            pending ??= queue.ReadAsync(token).AsTask();
            if (!pending.IsCompleted) speakers.Working();
            await Task.WhenAny(pending, speakers.Changed);
            if (speakers.Changed.IsCompleted) return;
            using var file = File.OpenRead(await pending);
            using var stream = new Mp3FileReaderBase(file, format => new AcmMp3FrameDecompressor(format));
            if (resume > TimeSpan.Zero) stream.CurrentTime = resume;
            clip = stream.WaveFormat.Channels == 1 ? new MonoToStereoProvider16(stream) : stream;
            bytesRead = 0;
            finished = false;
            try
            {
                if (!await PlayClipAsync(player, speakers.Changed, token)) return;
                pending = null;
                speakers.Working();
            }
            finally
            {
                // Allow for data read ahead into the two driver buffers when resuming an interrupted clip.
                resume = pending == null ? TimeSpan.Zero : stream.CurrentTime - TimeSpan.FromMilliseconds(Latency);
                clip = null;
            }
        }
    }

    private async Task<bool> PlayClipAsync(IWavePlayer player, Task changed, CancellationToken token)
    {
        var stopped = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Stopped(object? sender, StoppedEventArgs e) => stopped.TrySetResult(e.Exception);
        player.PlaybackStopped += Stopped;
        try
        {
            token.ThrowIfCancellationRequested();
            using var key = playbackPtt ? new PlaybackKey() : null;
            player.Play();
            long previous = 0;
            while (!stopped.Task.IsCompleted)
            {
                await Task.WhenAny(stopped.Task, changed, Task.Delay(1000, token));
                token.ThrowIfCancellationRequested();
                if (changed.IsCompleted) return false;
                long current = Interlocked.Read(ref bytesRead);
                if (current == previous && !stopped.Task.IsCompleted) return false;
                previous = current;
            }
            var error = await stopped.Task;
            if (error != null) throw error;
            return finished;
        }
        finally
        {
            if (!stopped.Task.IsCompleted)
            {
                player.Stop();
                await Task.WhenAny(stopped.Task, Task.Delay(250));
            }
            player.PlaybackStopped -= Stopped;
        }
    }
}
