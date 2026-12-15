using System.Runtime.InteropServices;
using System.Text;
using NAudio;
using NAudio.Wave;

namespace VoiceTransmute;

internal sealed record AudioDevice(string Id, string? Name, string? EndpointId = null)
{
    public static readonly AudioDevice Default = new("-1", "Windows default");
    public static readonly AudioDevice Off = new("off", "Off (typed speech only)");
    public override string ToString() => Name ?? $"Device {Id}";

    // Resolve command-line indices and older name-only preferences when devices are requested.
    public static AudioDevice Selection(bool input, string? index, string? saved, string? endpointId) => index switch
    {
        "off" when input => Off,
        "-1" => Default,
        not null => new(index, null),
        _ when input && saved == Off.Name => Off,
        _ when string.IsNullOrEmpty(saved) || saved == Default.Name => Default,
        _ => new("", saved, endpointId)
    };

    public AudioDevice? Find(List<AudioDevice> devices) =>
        devices.Find(d => EndpointId != null ? StringComparer.OrdinalIgnoreCase.Equals(d.EndpointId, EndpointId)
            : Name == null ? d.Id == Id : d.Name == Name);

    public static List<AudioDevice> List(bool input)
    {
        var devices = new List<AudioDevice>();
        int count = input ? WaveInEvent.DeviceCount : WaveInterop.waveOutGetNumDevs();
        if (count > 0) devices.Add(Default);
        for (int i = 0; i < count; i++)
        {
            try
            {
                string name;
                if (input) name = WaveInEvent.GetCapabilities(i).ProductName;
                else
                {
                    MmException.Try(WaveInterop.waveOutGetDevCaps(i, out var caps, Marshal.SizeOf<WaveOutCapabilities>()), "waveOutGetDevCaps");
                    name = caps.ProductName;
                }
                devices.Add(new(i.ToString(), name, GetEndpointId(i, input)));
            }
            catch (MmException) { } // A device can disappear between counting and reading its name.
        }
        if (input) devices.Add(Off);
        return devices;
    }

    // WinMM indices can change when the default device changes. Match the Windows endpoint instead.
    private static string? GetEndpointId(int index, bool input)
    {
        const int QueryFunctionInstanceId = 0x811;
        var id = new StringBuilder(512);
        int size = id.Capacity * sizeof(char);
        var result = input ? waveInMessage(index, QueryFunctionInstanceId, id, size)
                           : waveOutMessage(index, QueryFunctionInstanceId, id, size);
        return result == 0 && id.Length != 0 ? id.ToString() : null;
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int waveInMessage(nint number, int message, StringBuilder id, nint size);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int waveOutMessage(nint number, int message, StringBuilder id, nint size);
}
