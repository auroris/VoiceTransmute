using System.Runtime.InteropServices;
using NAudio;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace VoiceTransmute;

internal sealed class AudioConnection(AudioDevice selected, bool input, Action<string> report)
{
    private const int MaxRetries = 4;
    private readonly string label = input ? "Microphone" : "Playback device";
    private volatile TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int retries;
    private bool opened;

    public Task Changed => changed.Task;
    public void Invalidate() => changed.TrySetResult();
    public void DefaultChanged()
    {
        if (selected == AudioDevice.Default) Invalidate();
    }

    public void Removed(string id)
    {
        if (StringComparer.OrdinalIgnoreCase.Equals(selected.EndpointId, id)) Invalidate();
    }

    public void Opened() => opened = true;

    // A driver can open successfully and immediately fail when it starts moving samples.
    public void Working()
    {
        if (Interlocked.Exchange(ref retries, 0) != 0) report($"{label} reconnected.");
    }

    public async Task RunAsync(Func<int, Task> use, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var device = retries == 0 ? selected : selected.Find(AudioDevice.List(input));
                if (device != null)
                {
                    await use(int.Parse(device.Id));
                    token.ThrowIfCancellationRequested();
                }
            }
            catch (MmException error)
            {
                token.ThrowIfCancellationRequested();
                if (!opened) throw new InvalidOperationException($"Couldn't open {label.ToLowerInvariant()} '{selected}'. {error.Message}", error);
            }

            if (retries >= MaxRetries)
                throw new InvalidOperationException($"{label} '{selected}' could not reconnect after {MaxRetries} attempts. Session ended.");
            report($"{label} changed or disconnected. Reconnecting ({++retries}/{MaxRetries})…");
            await Task.Delay(250, token);
            // Coalesce notifications for multiple Windows roles during the wait.
            changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}

internal sealed class AudioNotifications(AudioConnection? microphone, AudioConnection playback) : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator enumerator = new();
    private bool registered;

    public void Start()
    {
        Marshal.ThrowExceptionForHR(enumerator.RegisterEndpointNotificationCallback(this));
        registered = true;
    }

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        // Changing the recording side of a virtual cable can invalidate its paired playback stream.
        // Signal the workers even in typed-only mode, without doing device I/O on the COM callback.
        if (flow == DataFlow.Capture)
        {
            microphone?.DefaultChanged();
            playback.Invalidate();
        }
        else if (flow == DataFlow.Render) playback.DefaultChanged();
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState state)
    {
        if (state != DeviceState.Active) OnDeviceRemoved(deviceId);
    }

    public void OnDeviceRemoved(string deviceId)
    {
        microphone?.Removed(deviceId);
        playback.Removed(deviceId);
    }

    public void OnDeviceAdded(string deviceId) { }
    public void OnPropertyValueChanged(string deviceId, PropertyKey key) { }

    public void Dispose()
    {
        try
        {
            if (registered) enumerator.UnregisterEndpointNotificationCallback(this);
        }
        finally
        {
            registered = false;
            enumerator.Dispose();
        }
    }
}
